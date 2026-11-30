// Direct-message inbox: stores the conversation threads shown in the dashboard.
// "Ghost" reading is simply the absence of a call: we never send a seen marker, so opening a thread here is invisible to the customer
// and does not mark anything as seen in Instagram. (Unread counters below are OUR dashboard's own state.)
using System.Text.Json;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Engine;

// What a new customer message looks like to the push notification.
public record InboxNotice(Guid AccountId, Guid ConversationId, string Title, string Body);

public class InboxService
{
    public const int ReplyWindowHours = 24;
    private readonly AppDbContext _db;
    public InboxService(AppDbContext db) => _db = db;

    public static string Preview(string kind, string? text) => kind switch
    {
        "image" => "🖼 تصویر",
        "video" => "🎬 ویدیو",
        "audio" => "🎤 پیام صوتی",
        "text" => (text ?? "").Length > 80 ? (text ?? "")[..80] + "…" : text ?? "",
        _ => string.IsNullOrWhiteSpace(text) ? "📎 پیوست" : text!,
    };

    public static string KindOf(string? attachmentType) => (attachmentType ?? "").ToLowerInvariant() switch
    {
        "" => "text", "image" => "image", "video" => "video", "audio" => "audio", _ => "other",
    };

    private async Task<(InstagramAccount? Acc, Conversation? Conv, bool IsNew)> GetOrCreateAsync(Guid boxAccountId, string userId, string username, CancellationToken ct)
    {
        var acc = await _db.InstagramAccounts.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.BoxAccountId == boxAccountId, ct);
        if (acc is null) return (null, null, false);
        return await GetOrCreateAsync(acc, userId, username, ct);
    }

    private async Task<(InstagramAccount? Acc, Conversation? Conv, bool IsNew)> GetOrCreateAsync(InstagramAccount acc, string userId, string username, CancellationToken ct)
    {
        var conv = await _db.Conversations.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.AccountId == acc.Id && c.IgUserId == userId, ct);
        var isNew = conv is null;
        if (conv is null)
        {
            conv = new Conversation { AccountId = acc.Id, IgUserId = userId, Username = username ?? "" };
            _db.Conversations.Add(conv);
        }
        else if (!string.IsNullOrWhiteSpace(username) && conv.Username != username) conv.Username = username;
        return (acc, conv, isNew);
    }

    private async Task<bool> AddAsync(Conversation conv, InboxMessage m, CancellationToken ct)
    {
        if (m.ExternalId is not null && await _db.InboxMessages.IgnoreQueryFilters().AnyAsync(x => x.ConversationId == conv.Id && x.ExternalId == m.ExternalId, ct))
            return false;                                          // webhook retry
        m.ConversationId = conv.Id;
        _db.InboxMessages.Add(m);
        conv.LastMessageAt = m.CreatedAt;
        conv.LastPreview = Preview(m.Kind, m.Text);
        conv.LastDirection = m.Direction;
        if (m.Direction == MessageDirection.In) { conv.LastInboundAt = m.CreatedAt; conv.UnreadCount++; }
        return true;
    }

    // Returns null when nothing new was stored (own message, unknown page, webhook retry).
    public async Task<InboxNotice?> RecordInboundAsync(IncomingEvent ev, CancellationToken ct)
    {
        var (acc, conv, _) = await GetOrCreateAsync(ev.BoxAccountId, ev.SenderIgId, ev.SenderUsername, ct);
        if (acc is null || conv is null) return null;
        if (ev.SenderIgId == acc.InstagramUserId) return null;
        var kind = KindOf(ev.AttachmentType);
        var added = await AddAsync(conv, new InboxMessage
        {
            Direction = MessageDirection.In, Kind = ev.AttachmentUrl is null && kind != "text" ? "other" : kind,
            Text = string.IsNullOrWhiteSpace(ev.Text) ? null : ev.Text, MediaUrl = ev.AttachmentUrl,
            StoryUrl = ev.IsStoryReply ? ev.StoryUrl ?? "" : null,
            ExternalId = ev.MessageId ?? ev.ExternalEventId, Source = "customer",
        }, ct);
        await _db.SaveChangesAsync(ct);
        if (!added) return null;
        var who = string.IsNullOrWhiteSpace(conv.Username) ? $"کاربر {ev.SenderIgId[^Math.Min(4, ev.SenderIgId.Length)..]}" : "@" + conv.Username;
        return new InboxNotice(acc.Id, conv.Id, who, Preview(kind, ev.Text));
    }

    // Sent by the page owner from the Instagram app (or by us: those are skipped, see RecordOutboundAsync).
    public async Task RecordEchoAsync(EchoEvent e, CancellationToken ct)
    {
        var (acc, conv, _) = await GetOrCreateAsync(e.BoxAccountId, e.CustomerId, "", ct);
        if (acc is null || conv is null) return;
        var kind = KindOf(e.AttachmentType);
        // our own sends are recorded when they are made; ignore their echo (same kind + text in the last 2 minutes)
        if (_db.Entry(conv).State != EntityState.Added)
        {
            var since = DateTime.UtcNow.AddMinutes(-2);
            var dup = await _db.InboxMessages.IgnoreQueryFilters().AnyAsync(x => x.ConversationId == conv.Id && x.Direction == MessageDirection.Out
                && x.CreatedAt > since && x.Kind == kind && x.Text == (string.IsNullOrWhiteSpace(e.Text) ? null : e.Text) && x.Source != "instagram", ct);
            if (dup) return;
        }
        await AddAsync(conv, new InboxMessage
        {
            Direction = MessageDirection.Out, Kind = kind, Text = string.IsNullOrWhiteSpace(e.Text) ? null : e.Text,
            MediaUrl = e.AttachmentUrl, ExternalId = e.MessageId ?? e.ExternalEventId, Source = "instagram",
        }, ct);
        await _db.SaveChangesAsync(ct);
    }

    // Called for every message WE send (automation or manual from the dashboard).
    public async Task RecordOutboundAsync(InstagramAccount acc, string customerId, string username, string kind, string? text, string? mediaUrl, string source, CancellationToken ct)
    {
        var (_, conv, _) = await GetOrCreateAsync(acc, customerId, username, ct);
        if (conv is null) return;
        await AddAsync(conv, new InboxMessage { Direction = MessageDirection.Out, Kind = kind, Text = text, MediaUrl = mediaUrl, Source = source }, ct);
        await _db.SaveChangesAsync(ct);
    }

    // BoxAPI has no "customer profile" action: get_profile always returns the PAGE's own profile, even when a user_id is sent
    // (verified in a live log). So a customer's name is only known when it comes with an event (comments carry from.username).
    public async Task NoteUsernameAsync(Guid boxAccountId, string userId, string username, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(username)) return;
        var acc = await _db.InstagramAccounts.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(a => a.BoxAccountId == boxAccountId, ct);
        if (acc is null) return;
        var conv = await _db.Conversations.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.AccountId == acc.Id && c.IgUserId == userId, ct);
        if (conv is null || conv.Username == username) return;
        conv.Username = username;
        await _db.SaveChangesAsync(ct);
    }
}

// Wraps the real gateway: every message we send (automation replies, follow-gate notices, follow-ups) is also written to the inbox thread.
// InboxService is resolved lazily from the scope.
public class InboxRecordingGateway : IInstagramGateway
{
    private readonly IInstagramGateway _inner;
    private readonly IServiceProvider _sp;
    private readonly ILogger<InboxRecordingGateway> _log;
    public InboxRecordingGateway(IInstagramGateway inner, IServiceProvider sp, ILogger<InboxRecordingGateway> log) { _inner = inner; _sp = sp; _log = log; }

    private async Task RecordAsync(InstagramAccount a, string customerId, string username, string kind, string? text, string? url, CancellationToken ct)
    {
        try { await _sp.GetRequiredService<InboxService>().RecordOutboundAsync(a, customerId, username, kind, text, url, "automation", ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { _log.LogWarning(ex, "Could not record outgoing message in the inbox"); }
    }

    public Task RequestFollowStatusAsync(InstagramAccount a, string customerId, CancellationToken ct) => _inner.RequestFollowStatusAsync(a, customerId, ct);
    private async Task AnsweredAsync(InstagramAccount a, string? commentId, CancellationToken ct)
    {
        try { await _sp.GetRequiredService<CommentService>().MarkAnsweredAsync(a.Id, commentId, "automation", ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { _log.LogWarning(ex, "Could not mark the comment as answered"); }
    }

    public async Task ReplyToCommentAsync(InstagramAccount a, string commentId, string text, CancellationToken ct)
    {
        await _inner.ReplyToCommentAsync(a, commentId, text, ct);
        await AnsweredAsync(a, commentId, ct);
    }

    public async Task SendTextAsync(InstagramAccount a, IncomingEvent src, string text, bool isFirst, CancellationToken ct, IEnumerable<InstaSaaS.Infrastructure.BoxApi.BoxButton>? buttons = null)
    {
        await _inner.SendTextAsync(a, src, text, isFirst, ct, buttons);
        if (src.Type == TriggerType.Comment) await AnsweredAsync(a, src.CommentId, ct);     // a private reply also counts as an answer
        await RecordAsync(a, src.SenderIgId, src.SenderUsername, "text", text, null, ct);
    }

    public async Task SendDirectTextAsync(InstagramAccount a, string recipientId, string text, CancellationToken ct)
    {
        await _inner.SendDirectTextAsync(a, recipientId, text, ct);
        await RecordAsync(a, recipientId, "", "text", text, null, ct);
    }

    public async Task SendAsync(InstagramAccount a, IncomingEvent src, Response r, bool isFirst, CancellationToken ct)
    {
        await _inner.SendAsync(a, src, r, isFirst, ct);
        if (src.Type == TriggerType.Comment) await AnsweredAsync(a, src.CommentId, ct);
        switch (r.MessageType)
        {
            case MessageType.Text: await RecordAsync(a, src.SenderIgId, src.SenderUsername, "text", r.Content, null, ct); break;
            case MessageType.Button:
                try
                {
                    var bc = System.Text.Json.JsonSerializer.Deserialize<InstaSaaS.Infrastructure.BoxApi.ButtonContent>(r.Content,
                        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    await RecordAsync(a, src.SenderIgId, src.SenderUsername, "text", bc?.Message ?? "", null, ct);
                }
                catch (System.Text.Json.JsonException) { }
                break;
            case MessageType.Image: await RecordAsync(a, src.SenderIgId, src.SenderUsername, "image", null, r.Content, ct); break;
            case MessageType.Video: await RecordAsync(a, src.SenderIgId, src.SenderUsername, "video", null, r.Content, ct); break;
            case MessageType.Audio: await RecordAsync(a, src.SenderIgId, src.SenderUsername, "audio", null, r.Content, ct); break;
            case MessageType.Showcase: await RecordAsync(a, src.SenderIgId, src.SenderUsername, "other", "🗂 ویترین", null, ct); break;
        }
    }
}
