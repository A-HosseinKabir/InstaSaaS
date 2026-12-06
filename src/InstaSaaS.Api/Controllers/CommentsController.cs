// Unanswered comments: posts overview -> comments of one post -> reply.
// Only comments that reached us by webhook are known (BoxAPI has no "list comments" action).
using InstaSaaS.Application.Billing;
using InstaSaaS.Domain;
using InstaSaaS.Engine;
using InstaSaaS.Infrastructure;
using InstaSaaS.Infrastructure.BoxApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Api;

public record CommentReplyDto(string Text, string? Via);       // Via: "Comment" (public, default) | "Dm" (private reply)

[ApiController, Route("api/comments"), Authorize(Policy = "AnyOrDelegate"), RequireFeature(PlanFeatures.UnansweredComments)]
public class CommentsController : ControllerBase
{
    public const int PageSize = 30, MaxPublic = 300, MaxPrivate = 1000;
    private readonly AppDbContext _db;
    private readonly BoxApiClient _box;
    private readonly AccessGuard _guard;
    private readonly CommentService _comments;
    private readonly InboxService _inbox;
    public CommentsController(AppDbContext db, BoxApiClient box, AccessGuard guard, CommentService comments, InboxService inbox)
    { _db = db; _box = box; _guard = guard; _comments = comments; _inbox = inbox; }

    private Task<bool> MayAsync(Guid accountId, CancellationToken ct) => _guard.HasAnyAsync(User, accountId, PagePerms.UnansweredComments, ct);

    // Every post of the page (from the last list_posts result) with its number of unanswered comments.
    // Posts we only know from comments (older than the fetched list, lives, ...) are listed after them.
    [HttpGet("posts")]
    public async Task<IActionResult> Posts([FromQuery] Guid accountId, CancellationToken ct)
    {
        if (!await _db.InstagramAccounts.AnyAsync(a => a.Id == accountId, ct)) return NotFound(new { error = "پیج پیدا نشد" });
        if (!await MayAsync(accountId, ct)) return Forbid();

        var counts = await _db.Comments.AsNoTracking().Where(c => c.AccountId == accountId)
            .GroupBy(c => c.MediaId)
            .Select(g => new { MediaId = g.Key, Total = g.Count(), Open = g.Count(c => c.AnsweredAt == null) }).ToListAsync(ct);
        var byMedia = counts.ToDictionary(c => c.MediaId);

        var row = await _db.ActionResults.AsNoTracking().FirstOrDefaultAsync(r => r.AccountId == accountId && r.Kind == "list_posts", ct);
        var posts = row is { Success: true } ? PostsParser.Parse(row.ResultJson) : new List<PostView>();
        var known = posts.Select(p => p.Id).ToHashSet();

        return Ok(new
        {
            updatedAt = row?.UpdatedAt,
            posts = posts.Select(p => new
            {
                p.Id, p.MediaType, p.ImageUrl, p.Permalink, p.Caption, p.Timestamp,
                unanswered = byMedia.TryGetValue(p.Id, out var c) ? c.Open : 0,
                total = c?.Total ?? 0,
            }),
            others = counts.Where(c => !known.Contains(c.MediaId) && c.Open > 0)
                .Select(c => new { mediaId = c.MediaId, unanswered = c.Open, total = c.Total }),
        });
    }

    // status: unanswered (default) | all
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid accountId, [FromQuery] string? mediaId, [FromQuery] string? status,
        [FromQuery] int skip = 0, CancellationToken ct = default)
    {
        if (!await _db.InstagramAccounts.AnyAsync(a => a.Id == accountId, ct)) return NotFound(new { error = "پیج پیدا نشد" });
        if (!await MayAsync(accountId, ct)) return Forbid();

        var q = _db.Comments.AsNoTracking().Where(c => c.AccountId == accountId && c.MediaId == (mediaId ?? ""));
        if (status != "all") q = q.Where(c => c.AnsweredAt == null);
        var rows = await q.OrderByDescending(c => c.CreatedAt).Skip(Math.Max(0, skip)).Take(PageSize + 1).ToListAsync(ct);
        return Ok(new
        {
            hasMore = rows.Count > PageSize,
            items = rows.Take(PageSize).Select(c => new { c.Id, c.Username, c.FromId, c.Text, c.CreatedAt, answered = c.AnsweredAt != null, c.AnsweredBy }),
        });
    }

    // Public reply under the comment, or (Via = "Dm") Instagram's one-time private reply. Both count as "answered".
    [Authorize(Policy = "AdminOrDelegate"), HttpPost("{id:guid}/reply")]
    public async Task<IActionResult> Reply(Guid id, CommentReplyDto dto, CancellationToken ct)
    {
        var c = await _db.Comments.Include(x => x.Account).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        if (!await MayAsync(c.AccountId, ct)) return Forbid();
        if (c.AnsweredAt is not null) return Conflict(new { error = "این کامنت قبلاً پاسخ داده شده است" });

        var text = dto.Text?.Trim() ?? "";
        var priv = string.Equals(dto.Via, "Dm", StringComparison.OrdinalIgnoreCase);
        var max = priv ? MaxPrivate : MaxPublic;
        if (text.Length == 0) return BadRequest(new { error = "متن پاسخ خالی است" });
        if (text.Length > max) return BadRequest(new { error = $"متن پاسخ حداکثر {max} کاراکتر باشد" });
        if (priv && DateTime.UtcNow - c.CreatedAt > TimeSpan.FromDays(7))
            return BadRequest(new { error = "پیام خصوصی فقط تا ۷ روز بعد از کامنت ممکن است؛ پاسخ عمومی بده." });

        try
        {
            if (priv) await _box.PrivateReply(c.Account.BoxAccountId, c.CommentId, text, null, ct);
            else await _box.ReplyComment(c.Account.BoxAccountId, c.CommentId, text, ct);
        }
        catch (Exception ex) when (ex is BoxApiException or HttpRequestException) { return StatusCode(502, new { error = "ارسال پاسخ از طریق BoxAPI ناموفق بود؛ کمی بعد دوباره تلاش کن." }); }

        await _comments.MarkAnsweredAsync(c.AccountId, c.CommentId, "manual", ct);
        if (priv) await _inbox.RecordOutboundAsync(c.Account, c.FromId, c.Username, "text", text, null, "manual", ct);
        return NoContent();
    }
}
