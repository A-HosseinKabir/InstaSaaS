// Automation engine: normalized event, keyword matcher, processor, follow-gate, queue + worker.
// Namespace is InstaSaaS.Engine (NOT ...Automation) so it can't clash with the Automation entity.
using System.Threading.Channels;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.EntityFrameworkCore;

using InstaSaaS.Infrastructure.BoxApi;

namespace InstaSaaS.Engine;

// Normalized event: the webhook parser converts raw BoxAPI JSON into this.
public record IncomingEvent(
    string ExternalEventId,      // unique id from provider, used for idempotency (webhooks are retried)
    Guid BoxAccountId,           // which of OUR connected pages received it
    TriggerType Type,            // Comment or Dm
    string SenderIgId,
    string SenderUsername,
    string Text,
    string? MediaId = null,
    string? CommentId = null,    // for comments: needed for private_reply
    string? MediaProductType = null,   // comments: FEED / REELS / STORY / LIVE ... (as sent by the provider)
    bool IsStoryReply = false,         // DMs: reply to / reaction on a story (message.reply_to.story)
    string? MessageId = null,          // DMs: Instagram message id (mid), used to de-duplicate the inbox
    string? AttachmentType = null,     // DMs: image | video | audio | file ... when the customer sent media
    string? AttachmentUrl = null,
    string? StoryUrl = null);          // DMs: preview of the story that was replied to (short-lived CDN link)

public record FollowResult(Guid BoxAccountId, string CustomerId, bool IsFollowing);

// Answer of an async BoxAPI action (event_type "action.list_posts" / "action.get_profile"); stored for the dashboard.
public record ActionResultEvent(string ExternalEventId, Guid BoxAccountId, string Kind, bool Success, string? ResultJson, string? ErrorJson, string? RequestJson = null);

// A message the page owner sent (echo): typed in the Instagram app or sent by us. Shown in the inbox thread.
public record EchoEvent(string ExternalEventId, Guid BoxAccountId, string CustomerId, string? Text, string? AttachmentType, string? AttachmentUrl, string? MessageId);

// A click on a postback button in a DM (BoxAPI event "messaging_postbacks"; data.postback.payload is what we put on the button).
public record PostbackEvent(string ExternalEventId, Guid BoxAccountId, string SenderIgId, string Payload);

// Payload of a user-defined "text button": clicking it behaves as if the customer typed that text in the DM.
public static class ButtonPayloads
{
    public const string Say = "say:";
    public const int MaxSayText = 200;
}

public interface IInstagramGateway
{
    Task RequestFollowStatusAsync(InstagramAccount a, string customerId, CancellationToken ct);
    Task SendAsync(InstagramAccount a, IncomingEvent src, Response r, bool isFirst, CancellationToken ct);
    Task SendTextAsync(InstagramAccount a, IncomingEvent src, string text, bool isFirst, CancellationToken ct, IEnumerable<BoxButton>? buttons = null);
    Task SendDirectTextAsync(InstagramAccount a, string recipientId, string text, CancellationToken ct); // used by follow-up worker
    Task ReplyToCommentAsync(InstagramAccount a, string commentId, string text, CancellationToken ct);   // public reply under the comment
}

public static class KeywordMatcher
{
    // Normalize Persian/Arabic variants so "کتاب" typed with an Arabic kaf still matches.
    public static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var c in s.Trim())
        {
            switch (c)
            {
                case 'ي': case 'ى': sb.Append('ی'); break;
                case 'ك': sb.Append('ک'); break;
                case '‌': case '‍': case 'ً': case 'ٌ': case 'ٍ':
                case 'َ': case 'ُ': case 'ِ': case 'ّ': case 'ْ': case 'ـ': break; // ZWNJ, harakat, tatweel
                case >= '۰' and <= '۹': sb.Append((char)('0' + (c - '۰'))); break;
                case >= '٠' and <= '٩': sb.Append((char)('0' + (c - '٠'))); break;
                default: sb.Append(char.ToLowerInvariant(c)); break;
            }
        }
        return string.Join(' ', sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static IEnumerable<string> SplitKeywords(string keywords) =>
        keywords.Split(new[] { ',', '،', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Normalize).Where(k => k.Length > 0);

    public static bool IsMatch(string text, string keywords, MatchType type)
    {
        var t = Normalize(text);
        if (t.Length == 0) return false;
        foreach (var k in SplitKeywords(keywords))
            if (type == MatchType.Exact ? t == k : t.Contains(k)) return true;
        return false;
    }
}

public static class AutomationScope
{
    public static IEnumerable<string> SplitIds(string? ids) =>
        (ids ?? "").Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // Does this automation apply to this event, before looking at keywords?
    public static bool InScope(Automation a, IncomingEvent ev)
    {
        if (ev.Type == TriggerType.Dm) return a.DmScope != DmScope.StoryReplyOnly || ev.IsStoryReply;
        var live = string.Equals(ev.MediaProductType, "LIVE", StringComparison.OrdinalIgnoreCase);
        return a.CommentScope switch
        {
            CommentScope.Live => live,
            CommentScope.SpecificPosts => !live && ev.MediaId is not null && SplitIds(a.PostIds).Contains(ev.MediaId),
            _ => !live
        };
    }
}

public static class SubscriptionRules
{
    public static bool IsActive(Tenant t, DateTime nowUtc) =>
        t.SubscriptionStatus is SubscriptionStatus.Active or SubscriptionStatus.Trial
        && (t.ExpireDate == null || t.ExpireDate > nowUtc);
}

public class AutomationProcessor
{
    private readonly AppDbContext _db;
    private readonly IInstagramGateway _ig;
    private readonly FollowGateService _followGate;
    private readonly ILogger<AutomationProcessor> _log;

    public AutomationProcessor(AppDbContext db, IInstagramGateway ig, FollowGateService followGate, ILogger<AutomationProcessor> log)
    { _db = db; _ig = ig; _followGate = followGate; _log = log; }

    public async Task ProcessAsync(IncomingEvent ev, CancellationToken ct)
    {
        if (ev.Type == TriggerType.Dm && string.IsNullOrWhiteSpace(ev.Text)) return;   // media-only message: stored in the inbox, nothing to match
        // No tenant in context here (background), so bypass the tenant filter on purpose and scope manually.
        var account = await _db.InstagramAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.BoxAccountId == ev.BoxAccountId && a.IsActive, ct);
        if (account is null) return;

        try
        {
            // Idempotency: skip duplicates (provider retries)
            var key = $"{account.Id}:{ev.ExternalEventId}";
            if (await _db.ProcessedEvents.AnyAsync(p => p.Id == key, ct)) return;
            _db.ProcessedEvents.Add(new ProcessedEvent { Id = key });
            await _db.SaveChangesAsync(ct);

            // Never answer our own messages (loop protection)
            if (ev.SenderIgId == account.InstagramUserId) return;

            // Any DM from this user counts as a reply and cancels pending follow-ups.
            // Must run BEFORE matching, so a follow-up created by this same DM is not cancelled.
            if (ev.Type == TriggerType.Dm)
                await _db.PendingFollowUps
                    .Where(p => p.AccountId == account.Id && p.IgUserId == ev.SenderIgId && !p.Replied && !p.FollowUpSent)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Replied, true), ct);

            // Subscription gate
            var tenant = await _db.Tenants.FirstAsync(t => t.Id == account.TenantId, ct);
            if (!SubscriptionRules.IsActive(tenant, DateTime.UtcNow))
            { await LogAsync(account.Id, ev.Type, "skipped", "subscription inactive", ct); return; }

            var candidates = await _db.Automations.IgnoreQueryFilters()
                .Include(a => a.Responses)
                .Where(a => a.AccountId == account.Id && a.IsActive && a.TriggerType == ev.Type)
                .OrderBy(a => a.Priority).ThenBy(a => a.Id)
                .ToListAsync(ct);

            // Every matching automation runs (ordered by Priority): a customer who says a word that is covered by a
            // keyword automation AND by an "any message" automation gets both answers.
            var hits = candidates.Where(a => AutomationScope.InScope(a, ev)
                && (a.MatchAll || KeywordMatcher.IsMatch(ev.Text, a.Keywords, a.MatchType))).ToList();
            if (hits.Count == 0) return;

            var first = true;                                     // first message of a comment trigger must be a private_reply
            var gateStarted = false;                              // only one follow-gate per event (the gate resumes a single automation)
            var publicSent = new HashSet<string>();
            foreach (var hit in hits)
            {
                var wantPublic = ev.Type == TriggerType.Comment && hit.ReplyChannel.HasFlag(ReplyChannel.Comment);
                var wantDm = ev.Type == TriggerType.Dm || hit.ReplyChannel.HasFlag(ReplyChannel.Dm);

                if (wantPublic && ev.CommentId is not null && !string.IsNullOrWhiteSpace(hit.PublicReplyText) && publicSent.Add(hit.PublicReplyText!))
                    await _ig.ReplyToCommentAsync(account, ev.CommentId, hit.PublicReplyText!, ct);

                if (!wantDm) continue;

                if (hit.RequireFollow)
                {
                    // follow-gate is its own step: check first, send the messages only for followers (resumed in FollowGateService)
                    if (gateStarted) continue;
                    gateStarted = true;
                    await _followGate.BeginAsync(account, hit, ev, 0, firstSent: !first, ct);
                    continue;
                }

                var stopped = false;
                foreach (var r in hit.Responses.OrderBy(r => r.SortOrder))
                {
                    if (r.RequireFollow)
                    {
                        // follow_status is async: persist state, resume in FollowGateService.ResolveAsync when the webhook answers
                        if (!gateStarted) { gateStarted = true; await _followGate.BeginAsync(account, hit, ev, r.SortOrder, firstSent: !first, ct); }
                        stopped = true;
                        break;
                    }
                    await _ig.SendAsync(account, ev, r, first, ct);
                    first = false;
                }
                if (stopped) continue;

                if (hit.FollowUpAfterHours is > 0)
                    _db.PendingFollowUps.Add(new PendingFollowUp
                    {
                        AccountId = account.Id, AutomationId = hit.Id, IgUserId = ev.SenderIgId,
                        SentAt = DateTime.UtcNow, DueAt = DateTime.UtcNow.AddHours(hit.FollowUpAfterHours.Value)
                    });
            }
            await _db.SaveChangesAsync(ct);
            await LogAsync(account.Id, ev.Type, "ok", null, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _log.LogError(ex, "Automation failed for account {Account}", ev.BoxAccountId);
            await LogAsync(account.Id, ev.Type, "error", ex.Message, ct);
        }
    }

    private async Task LogAsync(Guid accountId, TriggerType t, string status, string? err, CancellationToken ct)
    {
        _db.Logs.Add(new LogEntry { AccountId = accountId, EventType = t.ToString(), Status = status, ErrorMessage = err });
        await _db.SaveChangesAsync(ct);
    }
}

public class FollowGateService
{
    public const string RetryPayloadPrefix = "follow_retry:";
    private const string NoticeText = "برای دریافت این پیام ابتدا پیج را دنبال کنید، سپس روی دکمه‌ی زیر بزنید 🙏";
    private const string RetryButtonTitle = "دنبال کردم ✅";
    private readonly AppDbContext _db;
    private readonly IInstagramGateway _ig;
    private readonly ILogger<FollowGateService> _log;
    public FollowGateService(AppDbContext db, IInstagramGateway ig, ILogger<FollowGateService> log) { _db = db; _ig = ig; _log = log; }

    public async Task BeginAsync(InstagramAccount acc, Automation auto, IncomingEvent ev, int resumeSort, bool firstSent, CancellationToken ct)
    {
        _db.FollowChecks.Add(new FollowCheck
        {
            AccountId = acc.Id, AutomationId = auto.Id, SenderIgId = ev.SenderIgId, SenderUsername = ev.SenderUsername,
            EventType = ev.Type, CommentId = ev.CommentId, Text = ev.Text, ResumeFromSort = resumeSort, FirstSent = firstSent
        });
        await _db.SaveChangesAsync(ct);
        await _ig.RequestFollowStatusAsync(acc, ev.SenderIgId, ct);
    }

    // The user pressed "I followed": re-open the stored check and ask BoxAPI for the follow status again.
    // The answer arrives as a FollowResult and goes through ResolveAsync (sends the gated messages, or the notice again).
    public async Task RetryAsync(PostbackEvent p, CancellationToken ct)
    {
        if (!p.Payload.StartsWith(RetryPayloadPrefix, StringComparison.Ordinal)
            || !Guid.TryParse(p.Payload[RetryPayloadPrefix.Length..], out var checkId)) return;
        var acc = await _db.InstagramAccounts.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.BoxAccountId == p.BoxAccountId && a.IsActive, ct);
        if (acc is null) return;

        var now = DateTime.UtcNow;
        var oldest = now.AddHours(-23);                            // inside Instagram's 24h messaging window
        // Atomic claim: a duplicate click/webhook finds Done=false and does nothing.
        // FirstSent=true because the notice already opened the conversation (it used the private reply for comments).
        var claimed = await _db.FollowChecks
            .Where(c => c.Id == checkId && c.AccountId == acc.Id && c.SenderIgId == p.SenderIgId && c.Done && c.CreatedAt > oldest)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Done, false).SetProperty(c => c.CreatedAt, now).SetProperty(c => c.FirstSent, true), ct);
        if (claimed == 0) return;
        await _ig.RequestFollowStatusAsync(acc, p.SenderIgId, ct);
    }

    public async Task ResolveAsync(FollowResult r, CancellationToken ct)
    {
        var acc = await _db.InstagramAccounts.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.BoxAccountId == r.BoxAccountId, ct);
        if (acc is null) return;

        var cutoff = DateTime.UtcNow.AddMinutes(-10);
        // AsNoTracking + atomic claim: always sees fresh values and a duplicate webhook can't be processed twice.
        var chk = await _db.FollowChecks.AsNoTracking()
            .Where(c => c.AccountId == acc.Id && c.SenderIgId == r.CustomerId && !c.Done && c.CreatedAt > cutoff)
            .OrderByDescending(c => c.CreatedAt).FirstOrDefaultAsync(ct);
        if (chk is null) return;                                   // stale or duplicate result
        var claimed = await _db.FollowChecks.Where(c => c.Id == chk.Id && !c.Done)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Done, true), ct);
        if (claimed == 0) return;

        var ev = new IncomingEvent($"resume:{chk.Id}", acc.BoxAccountId, chk.EventType, chk.SenderIgId, chk.SenderUsername, chk.Text, null, chk.CommentId);
        try
        {
            var auto = await _db.Automations.IgnoreQueryFilters().Include(a => a.Responses).FirstAsync(a => a.Id == chk.AutomationId, ct);
            if (!r.IsFollowing)
            {
                await _db.FollowChecks.Where(c => c.Id == chk.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.WasNotFollowing, true), ct);
                var noticeText = string.IsNullOrWhiteSpace(auto.FollowNoticeText) ? NoticeText : auto.FollowNoticeText!;
                var buttonTitle = string.IsNullOrWhiteSpace(auto.FollowButtonText) ? RetryButtonTitle : auto.FollowButtonText!;
                // NOTE: for comment triggers this consumes the single private reply allowed per comment.
                var retryButton = new[] { new BoxButton("postback", buttonTitle, RetryPayloadPrefix + chk.Id) };
                await _ig.SendTextAsync(acc, ev, noticeText, !chk.FirstSent, ct, retryButton);
                _db.Logs.Add(new LogEntry { AccountId = acc.Id, EventType = chk.EventType.ToString(), Status = "follow_required" });
                await _db.SaveChangesAsync(ct);
                return;
            }

            if (chk.WasNotFollowing)                                // a follower we won through the follow-gate
                await _db.FollowChecks.Where(c => c.Id == chk.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Converted, true), ct);
            var first = !chk.FirstSent;
            foreach (var resp in auto.Responses.Where(x => x.SortOrder >= chk.ResumeFromSort).OrderBy(x => x.SortOrder))
            {
                await _ig.SendAsync(acc, ev, resp, first, ct);
                first = false;
            }
            if (auto.FollowUpAfterHours is > 0)
                _db.PendingFollowUps.Add(new PendingFollowUp
                {
                    AccountId = acc.Id, AutomationId = auto.Id, IgUserId = chk.SenderIgId,
                    SentAt = DateTime.UtcNow, DueAt = DateTime.UtcNow.AddHours(auto.FollowUpAfterHours.Value)
                });
            _db.Logs.Add(new LogEntry { AccountId = acc.Id, EventType = chk.EventType.ToString(), Status = "ok" });
            await _db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _log.LogError(ex, "Resume after follow check failed");
            _db.Logs.Add(new LogEntry { AccountId = acc.Id, EventType = chk.EventType.ToString(), Status = "error", ErrorMessage = ex.Message });
            await _db.SaveChangesAsync(ct);
        }
    }
}

// Work items: IncomingEvent (message/comment), FollowResult (async follow-status answer) or PostbackEvent (button click).
// In-memory: items still queued are lost on restart (see "known limitations").
public class EventQueue
{
    private readonly Channel<object> _ch = Channel.CreateBounded<object>(5000);
    public bool TryEnqueue(object item) => _ch.Writer.TryWrite(item);
    public IAsyncEnumerable<object> ReadAllAsync(CancellationToken ct) => _ch.Reader.ReadAllAsync(ct);
}

public class EventWorker : BackgroundService
{
    private readonly EventQueue _q;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<EventWorker> _log;
    public EventWorker(EventQueue q, IServiceScopeFactory s, ILogger<EventWorker> log) { _q = q; _scopes = s; _log = log; }

    // The inbox is a side feature: a failure there must never stop the automation for the same message.
    private async Task TryInbox(Func<Task> act)
    {
        try { await act(); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { _log.LogError(ex, "Inbox recording failed"); }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var item in _q.ReadAllAsync(ct))
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var sp = scope.ServiceProvider;
                    if (item is IncomingEvent e)
                    {
                        if (e.Type == TriggerType.Dm) await TryInbox(() => sp.GetRequiredService<InboxService>().RecordInboundAsync(e, ct));
                        else
                        {
                            await TryInbox(() => sp.GetRequiredService<InboxService>().NoteUsernameAsync(e.BoxAccountId, e.SenderIgId, e.SenderUsername, ct));
                            await TryInbox(() => sp.GetRequiredService<CommentService>().RecordAsync(e, ct));   // for the "unanswered comments" screen
                        }   // comments carry the commenter's @username
                        await sp.GetRequiredService<AutomationProcessor>().ProcessAsync(e, ct);
                    }
                    else if (item is EchoEvent echo) await TryInbox(() => sp.GetRequiredService<InboxService>().RecordEchoAsync(echo, ct));
                    else if (item is FollowResult f) await sp.GetRequiredService<FollowGateService>().ResolveAsync(f, ct);
                    else if (item is ActionResultEvent ar) await sp.GetRequiredService<ActionResultService>().StoreAsync(ar, ct);
                    else if (item is PostbackEvent pb)
                    {
                        if (pb.Payload.StartsWith(ButtonPayloads.Say, StringComparison.Ordinal))
                        {
                            var said = pb.Payload[ButtonPayloads.Say.Length..].Trim();
                            if (said.Length > 0)
                            {
                                var ev = new IncomingEvent(pb.ExternalEventId, pb.BoxAccountId, TriggerType.Dm, pb.SenderIgId, "", said);
                                await TryInbox(() => sp.GetRequiredService<InboxService>().RecordInboundAsync(ev, ct));
                                await sp.GetRequiredService<AutomationProcessor>().ProcessAsync(ev, ct);
                            }
                        }
                        else await sp.GetRequiredService<FollowGateService>().RetryAsync(pb, ct);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { _log.LogError(ex, "Worker item failed"); }   // one bad item must not kill the loop
            }
        }
        catch (OperationCanceledException) { /* shutting down */ }
    }
}

public class ActionResultService
{
    private readonly AppDbContext _db;
    private readonly ILogger<ActionResultService> _log;
    public ActionResultService(AppDbContext db, ILogger<ActionResultService> log) { _db = db; _log = log; }

    public async Task StoreAsync(ActionResultEvent e, CancellationToken ct)
    {
        // Logged in full on purpose: the field names of these payloads are not documented, so we may need to adjust the parsers.
        _log.LogInformation("BoxAPI action result {Kind} success={Success} result={Result} error={Error}", e.Kind, e.Success, e.ResultJson, e.ErrorJson);
        var acc = await _db.InstagramAccounts.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(a => a.BoxAccountId == e.BoxAccountId, ct);
        if (acc is null) return;
        var row = await _db.ActionResults.FirstOrDefaultAsync(r => r.AccountId == acc.Id && r.Kind == e.Kind, ct);
        if (row is null) { row = new BoxActionResult { AccountId = acc.Id, Kind = e.Kind }; _db.ActionResults.Add(row); }
        row.Success = e.Success; row.ResultJson = e.ResultJson; row.ErrorJson = e.ErrorJson; row.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }
}
