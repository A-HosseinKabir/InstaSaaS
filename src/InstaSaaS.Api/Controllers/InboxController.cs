// Direct-message inbox. Reading is "ghost": nothing here ever tells Instagram that a message was seen.
using InstaSaaS.Application.Billing;
using InstaSaaS.Domain;
using InstaSaaS.Engine;
using InstaSaaS.Infrastructure;
using InstaSaaS.Infrastructure.BoxApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Api;

public record InboxSendDto(string Type, string Content);
public record InboxLabelsDto(List<string> Labels);
public record InboxFlagsDto(bool? Starred, bool? Pinned);

[ApiController, Route("api/inbox"), Authorize(Policy = "AnyOrDelegate"), RequireFeature(PlanFeatures.Inbox)]
public class InboxController : ControllerBase
{
    public const int MaxText = 1000, PageSize = 50, MessagePage = 100;
    private readonly AppDbContext _db;
    private readonly BoxApiGateway _gateway;
    private readonly InboxService _inbox;
    private readonly AccessGuard _guard;
    public InboxController(AppDbContext db, BoxApiGateway gateway, InboxService inbox, AccessGuard guard) { _db = db; _gateway = gateway; _inbox = inbox; _guard = guard; }

    // null = allowed. A delegate needs the Inbox permission on the conversation's page.
    private async Task<IActionResult?> DenyAsync(Guid conversationId, CancellationToken ct)
    {
        var accId = await _db.Conversations.AsNoTracking().Where(c => c.Id == conversationId).Select(c => (Guid?)c.AccountId).FirstOrDefaultAsync(ct);
        if (accId is null) return NotFound();
        return await _guard.HasAnyAsync(User, accId.Value, PagePerms.Inbox, ct) ? null : Forbid();
    }
    private Guid Tid => Guid.Parse(User.FindFirst("tid")!.Value);

    public static readonly (string Key, ConversationLabels Flag, string Title)[] AllLabels =
    {
        ("AwaitingPayment", ConversationLabels.AwaitingPayment, "منتظر واریز"),
        ("Purchased", ConversationLabels.Purchased, "خرید نهایی"),
        ("NeedsFollowUp", ConversationLabels.NeedsFollowUp, "نیاز به پیگیری"),
        ("Important", ConversationLabels.Important, "مهم"),
    };

    private static List<string> LabelKeys(ConversationLabels l) => AllLabels.Where(x => l.HasFlag(x.Flag)).Select(x => x.Key).ToList();
    private static bool CanReply(Conversation c) => c.LastInboundAt is not null && DateTime.UtcNow - c.LastInboundAt.Value < TimeSpan.FromHours(InboxService.ReplyWindowHours);

    [HttpGet("labels")]
    public IActionResult Labels() => Ok(AllLabels.Select(x => new { key = x.Key, title = x.Title }));

    // filter: all | unanswered | starred ; labels: comma-separated label keys, any of them (plus the pseudo-label "Answered" = we wrote last)
    // q: search in names and message texts. Pinned conversations come first.
    [HttpGet("conversations")]
    public async Task<IActionResult> List([FromQuery] Guid accountId, [FromQuery] string? filter, [FromQuery] string? labels,
        [FromQuery] string? q, [FromQuery] int skip = 0, [FromQuery] int take = PageSize, CancellationToken ct = default)
    {
        if (!await _db.InstagramAccounts.AnyAsync(a => a.Id == accountId, ct)) return NotFound(new { error = "پیج پیدا نشد" });
        if (!await _guard.HasAnyAsync(User, accountId, PagePerms.Inbox, ct)) return Forbid();
        take = Math.Clamp(take, 1, PageSize); skip = Math.Max(0, skip);

        var query = _db.Conversations.AsNoTracking().Where(c => c.AccountId == accountId);
        if (filter == "unanswered") query = query.Where(c => c.LastDirection == MessageDirection.In);
        if (filter == "starred") query = query.Where(c => c.IsStarred);
        var wanted = (labels ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (wanted.Count > 0)
        {
            var mask = AllLabels.Where(x => wanted.Contains(x.Key)).Aggregate(ConversationLabels.None, (m, x) => m | x.Flag);
            var answered = wanted.Contains("Answered");
            query = query.Where(c => (mask != ConversationLabels.None && (c.Labels & mask) != ConversationLabels.None)
                                      || (answered && c.LastDirection == MessageDirection.Out));
        }
        var term = (q ?? "").Trim();
        if (term.Length > 0)
            query = query.Where(c => c.Username.Contains(term) || c.IgUserId == term
                || _db.InboxMessages.Any(m => m.ConversationId == c.Id && m.Text != null && m.Text.Contains(term)));

        var rows = await query.OrderByDescending(c => c.IsPinned).ThenByDescending(c => c.LastMessageAt).Skip(skip).Take(take + 1).ToListAsync(ct);
        return Ok(new
        {
            hasMore = rows.Count > take,
            items = rows.Take(take).Select(c => new
            {
                c.Id, igUserId = c.IgUserId, username = c.Username, profilePhotoUrl = c.ProfilePhotoUrl,
                lastPreview = c.LastPreview, lastAt = c.LastMessageAt, lastDirection = c.LastDirection.ToString(),
                unread = c.UnreadCount, labels = LabelKeys(c.Labels), canReply = CanReply(c), starred = c.IsStarred, pinned = c.IsPinned,
            }),
        });
    }

    // Opening a thread does NOT mark it read and does NOT send a seen marker; POST {id}/read only clears OUR unread counter.
    [HttpGet("conversations/{id:guid}")]
    public async Task<IActionResult> Get(Guid id, [FromQuery] DateTime? before, CancellationToken ct)
    {
        if (await DenyAsync(id, ct) is { } denied) return denied;
        var c = await _db.Conversations.AsNoTracking().Include(x => x.Account).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        var q = _db.InboxMessages.AsNoTracking().Where(m => m.ConversationId == id);
        if (before is not null) q = q.Where(m => m.CreatedAt < before);
        var msgs = (await q.OrderByDescending(m => m.CreatedAt).Take(MessagePage + 1).ToListAsync(ct)).AsEnumerable().Reverse().ToList();
        var hasMore = msgs.Count > MessagePage;
        if (hasMore) msgs = msgs.Skip(1).ToList();
        return Ok(new
        {
            conversation = new
            {
                c.Id, igUserId = c.IgUserId, username = c.Username, profilePhotoUrl = c.ProfilePhotoUrl, unread = c.UnreadCount,
                labels = LabelKeys(c.Labels), canReply = CanReply(c), lastInboundAt = c.LastInboundAt, starred = c.IsStarred, pinned = c.IsPinned,
                ghostMode = !c.Account.SendSeen,
            },
            hasMore,
            messages = msgs.Select(m => new { m.Id, direction = m.Direction.ToString(), kind = m.Kind, text = m.Text, mediaUrl = m.MediaUrl, storyUrl = m.StoryUrl, source = m.Source, createdAt = m.CreatedAt }),
        });
    }

    [HttpPost("conversations/{id:guid}/read")]
    public async Task<IActionResult> MarkReadLocally(Guid id, CancellationToken ct)
    {
        if (await DenyAsync(id, ct) is { } denied) return denied;
        var c = await _db.Conversations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        if (c.UnreadCount != 0) { c.UnreadCount = 0; await _db.SaveChangesAsync(ct); }
        return NoContent();
    }

    [Authorize(Policy = "AdminOrDelegate"), HttpPut("conversations/{id:guid}/flags")]
    public async Task<IActionResult> SetFlags(Guid id, InboxFlagsDto dto, CancellationToken ct)
    {
        if (await DenyAsync(id, ct) is { } denied) return denied;
        var c = await _db.Conversations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        if (dto.Starred is { } s) c.IsStarred = s;
        if (dto.Pinned is { } p) c.IsPinned = p;
        await _db.SaveChangesAsync(ct);
        return Ok(new { starred = c.IsStarred, pinned = c.IsPinned });
    }

    // Only when ghost mode is OFF: tells Instagram the customer's latest messages were seen. Idempotent per customer message.
    [Authorize(Policy = "AdminOrDelegate"), HttpPost("conversations/{id:guid}/seen")]
    public async Task<IActionResult> MarkSeen(Guid id, CancellationToken ct)
    {
        if (await DenyAsync(id, ct) is { } denied) return denied;
        var c = await _db.Conversations.Include(x => x.Account).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        if (!c.Account.SendSeen) return NoContent();                                  // ghost mode: never
        if (c.LastInboundAt is null || (c.SeenAt is not null && c.SeenAt >= c.LastInboundAt)) return NoContent();
        try { await _gateway.MarkSeenAsync(c.Account, c.IgUserId, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { return StatusCode(501, new { error = "ثبت «دیده‌شده» در اینستاگرام انجام نشد (BoxAPI ممکن است این قابلیت را نداشته باشد)." }); }
        c.SeenAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize(Policy = "AdminOrDelegate"), HttpPut("conversations/{id:guid}/labels")]
    public async Task<IActionResult> SetLabels(Guid id, InboxLabelsDto dto, CancellationToken ct)
    {
        if (await DenyAsync(id, ct) is { } denied) return denied;
        var c = await _db.Conversations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        var flags = ConversationLabels.None;
        foreach (var k in dto.Labels ?? new()) { var l = AllLabels.FirstOrDefault(x => x.Key == k); if (l.Key is null) return BadRequest(new { error = "برچسب نامعتبر است" }); flags |= l.Flag; }
        c.Labels = flags;
        await _db.SaveChangesAsync(ct);
        return Ok(new { labels = LabelKeys(c.Labels) });
    }

    [Authorize(Policy = "AdminOrDelegate"), HttpPost("conversations/{id:guid}/messages")]
    public async Task<IActionResult> Send(Guid id, InboxSendDto dto, CancellationToken ct)
    {
        if (await DenyAsync(id, ct) is { } denied) return denied;
        var c = await _db.Conversations.Include(x => x.Account).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        if (!CanReply(c)) return Conflict(new { error = "پنجرهٔ پاسخ ۲۴ ساعته بسته شده است. اینستاگرام فقط تا ۲۴ ساعت بعد از آخرین پیام مشتری اجازهٔ پاسخ می‌دهد." });
        if (!c.Account.IsActive) return Conflict(new { error = "اتصال پیج منقضی یا غیرفعال است" });

        var type = (dto.Type ?? "").Trim();
        var content = (dto.Content ?? "").Trim();
        MessageType mt; string kind;
        switch (type)
        {
            case "Text":
                if (content.Length == 0 || content.Length > MaxText) return BadRequest(new { error = $"متن باید بین ۱ تا {MaxText} حرف باشد" });
                mt = MessageType.Text; kind = "text"; break;
            case "Image": mt = MessageType.Image; kind = "image"; break;
            case "Video": mt = MessageType.Video; kind = "video"; break;
            case "Audio": mt = MessageType.Audio; kind = "audio"; break;
            default: return BadRequest(new { error = "نوع پیام نامعتبر است" });
        }
        if (mt != MessageType.Text)
        {
            // only files uploaded to OUR server by this workspace (Instagram fetches them from there)
            if (!Uri.TryCreate(content, UriKind.Absolute, out var u) || !u.AbsolutePath.StartsWith("/media/", StringComparison.Ordinal))
                return BadRequest(new { error = "فقط فایل‌های آپلودشده مجاز هستند" });
            var name = u.AbsolutePath["/media/".Length..];
            if (!await _db.MediaFiles.AnyAsync(m => m.StoredName == name && m.TenantId == Tid && m.Kind == kind, ct))
                return BadRequest(new { error = "فایل پیدا نشد؛ دوباره آپلود کنید" });
        }

        var ev = new IncomingEvent("manual:" + Guid.NewGuid(), c.Account.BoxAccountId, TriggerType.Dm, c.IgUserId, c.Username, "");
        try { await _gateway.SendAsync(c.Account, ev, new Response { MessageType = mt, Content = content }, false, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { return StatusCode(502, new { error = "ارسال انجام نشد. کمی بعد دوباره تلاش کنید." }); }

        await _inbox.RecordOutboundAsync(c.Account, c.IgUserId, c.Username, kind, mt == MessageType.Text ? content : null, mt == MessageType.Text ? null : content, "manual", ct);
        return Accepted();
    }
}
