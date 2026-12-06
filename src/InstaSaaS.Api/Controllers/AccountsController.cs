using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using InstaSaaS.Infrastructure.BoxApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InstaSaaS.Api;

public record GhostDto(bool Enabled);

[ApiController, Route("api/accounts")]
public class AccountsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly BoxApiClient _box;
    private readonly BoxApiOptions _opt;
    private readonly IConfiguration _cfg;
    private readonly ILogger<AccountsController> _log;
    private readonly AccessGuard _guard;
    private readonly InstaSaaS.Application.Billing.PlanLimitsService _limits;
    public AccountsController(AppDbContext db, BoxApiClient box, IOptions<BoxApiOptions> opt, IConfiguration cfg, ILogger<AccountsController> log, AccessGuard guard, InstaSaaS.Application.Billing.PlanLimitsService limits)
    { _db = db; _box = box; _opt = opt.Value; _cfg = cfg; _log = log; _guard = guard; _limits = limits; }

    private Guid Tid => Guid.Parse(User.FindFirst("tid")!.Value);
    private Guid Uid => Guid.Parse(User.FindFirst("sub")!.Value);

    // Step 1: dashboard calls this, then sends the user's browser to the returned URL (official Instagram login via BoxAPI)
    [Authorize(Policy = "AdminOrAbove"), HttpPost("connect")]
    public async Task<IActionResult> Connect(CancellationToken ct)
    {
        var limits = await _limits.ForTenantAsync(Tid, ct);
        var count = await _db.InstagramAccounts.CountAsync(a => a.TenantId == Tid, ct);
        var max = limits.MaxAccounts;
        if (count >= max) return StatusCode(429, new { code = "plan_limit", error = "سقف تعداد پیج‌های پلن شما پر شده است" });
        if (string.IsNullOrWhiteSpace(_opt.InstagramOauthUrl)) return StatusCode(503, new { error = "اتصال پیج هنوز پیکربندی نشده است" });

        var s = new ConnectSession { TenantId = Tid, UserId = Uid };
        _db.ConnectSessions.Add(s);
        await _db.SaveChangesAsync(ct);

        var sep = _opt.InstagramOauthUrl.Contains('?') ? '&' : '?';
        return Ok(new { url = $"{_opt.InstagramOauthUrl}{sep}id={s.Id}" });
    }

    // Step 2: BoxAPI redirects the browser here (Redirect URL in the BoxAPI panel; must be under your registered domain).
    // Query params are user-controllable: we trust only "id" (our one-time session), then VERIFY the account against BoxAPI's own list.
    [AllowAnonymous, HttpGet("callback")]
    public async Task<IActionResult> Callback([FromQuery] Guid id, [FromQuery(Name = "account_id")] Guid accountId, CancellationToken ct)
    {
        var front = (_cfg["Frontend:BaseUrl"] ?? "").TrimEnd('/');
        var cutoff = DateTime.UtcNow.AddHours(-1);
        var s = await _db.ConnectSessions.FirstOrDefaultAsync(x => x.Id == id && !x.Completed && x.CreatedAt > cutoff, ct);
        if (s is null) return Redirect($"{front}/dashboard/accounts?status=error&reason=session");

        BoxAccountInfo? info;
        try { info = (await _box.ListAccounts(ct)).FirstOrDefault(a => a.Id == accountId); }
        catch (Exception ex) when (ex is BoxApiException or HttpRequestException)
        {
            _log.LogWarning(ex, "BoxAPI account lookup failed");
            await (HttpContext.RequestServices.GetService<InstaSaaS.Application.Settings.ErrorSink>()?.ReportAsync(ErrorKind.Instagram, "connect: " + ex.Message) ?? Task.CompletedTask);
            return Redirect($"{front}/dashboard/accounts?status=error&reason=boxapi");
        }
        if (info is null) return Redirect($"{front}/dashboard/accounts?status=error&reason=not_found");

        var existing = await _db.InstagramAccounts.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.BoxAccountId == info.Id, ct);
        if (existing is not null && existing.TenantId != s.TenantId)
            return Redirect($"{front}/dashboard/accounts?status=error&reason=already_linked");

        if (existing is null)
            _db.InstagramAccounts.Add(new InstagramAccount
            {
                TenantId = s.TenantId, BoxAccountId = info.Id, InstagramUserId = info.InstagramUserId,
                Username = info.Username, IsActive = info.IsActive, ExpiresAt = info.ExpiresAt, ProfilePhotoUrl = info.ProfilePhoto
            });
        else { existing.Username = info.Username; existing.IsActive = info.IsActive; existing.ExpiresAt = info.ExpiresAt; existing.ProfilePhotoUrl = info.ProfilePhoto; }

        s.Completed = true;
        await _db.SaveChangesAsync(ct);
        return Redirect($"{front}/dashboard/accounts?status=success");
    }

    // perms: what the caller may use on that page (15 = everything; a delegate only sees the pages shared with them).
    [Authorize(Policy = "AnyOrDelegate"), HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var rows = await _db.InstagramAccounts.AsNoTracking().Select(a => new { a.Id, a.Username, a.IsActive, a.ExpiresAt, a.ProfilePhotoUrl, ghostMode = !a.SendSeen }).ToListAsync(ct);
        if (!AccessGuard.IsDelegate(User)) return Ok(rows.Select(a => new { a.Id, a.Username, a.IsActive, a.ExpiresAt, a.ProfilePhotoUrl, a.ghostMode, perms = (int)PagePerms.All }));
        var mine = await _guard.MineAsync(User, ct);
        return Ok(rows.Where(a => mine.ContainsKey(a.Id)).Select(a => new { a.Id, a.Username, a.IsActive, a.ExpiresAt, a.ProfilePhotoUrl, a.ghostMode, perms = (int)mine[a.Id] }));
    }

    // Ghost mode (default ON): reading the inbox never marks messages as seen. Turning it OFF makes opening a thread send "seen".
    [Authorize(Policy = "AdminOrDelegate"), HttpPut("{id:guid}/ghost")]
    public async Task<IActionResult> SetGhost(Guid id, GhostDto dto, CancellationToken ct)
    {
        if (!await _guard.HasAnyAsync(User, id, PagePerms.Inbox, ct)) return Forbid();
        var acc = await _db.InstagramAccounts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (acc is null) return NotFound();
        acc.SendSeen = !dto.Enabled;
        await _db.SaveChangesAsync(ct);
        return Ok(new { ghostMode = !acc.SendSeen });
    }

    // Refresh name/photo from BoxAPI's account list (sync, documented shape) and also ask get_profile (async; its raw answer is logged
    // by the webhook handler so we can see its real fields).
    [Authorize(Policy = "AdminOrAbove"), HttpPost("{id:guid}/refresh-profile")]
    public async Task<IActionResult> RefreshProfile(Guid id, CancellationToken ct)
    {
        var acc = await _db.InstagramAccounts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (acc is null) return NotFound();
        try
        {
            var info = (await _box.ListAccounts(ct)).FirstOrDefault(a => a.Id == acc.BoxAccountId);
            if (info is not null) { acc.Username = info.Username; acc.ProfilePhotoUrl = info.ProfilePhoto; acc.IsActive = info.IsActive; acc.ExpiresAt = info.ExpiresAt; await _db.SaveChangesAsync(ct); }
            await _box.RequestGetProfile(acc.BoxAccountId, ct);
        }
        catch (Exception ex) when (ex is BoxApiException or HttpRequestException) { return StatusCode(502, new { error = "دریافت اطلاعات پیج از BoxAPI ناموفق بود" }); }
        return Ok(new { acc.Id, acc.Username, acc.ProfilePhotoUrl });
    }

    // Posts for the "specific posts" picker. BoxAPI answers by webhook: POST refresh -> poll GET until updatedAt changes.
    [Authorize(Policy = "AdminOrDelegate"), HttpPost("{id:guid}/posts/refresh")]
    public async Task<IActionResult> RefreshPosts(Guid id, [FromQuery] int limit = 30, CancellationToken ct = default)
    {
        if (!await _guard.HasAnyAsync(User, id, PagePerms.CommentAutomations | PagePerms.UnansweredComments, ct)) return Forbid();
        var acc = await _db.InstagramAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
        if (acc is null) return NotFound();
        try { await _box.RequestListPosts(acc.BoxAccountId, Math.Clamp(limit, 1, 100), ct); }
        catch (Exception ex) when (ex is BoxApiException or HttpRequestException) { return StatusCode(502, new { error = "درخواست لیست پست‌ها از BoxAPI ناموفق بود" }); }
        return Accepted();
    }

    [Authorize(Policy = "AnyOrDelegate"), HttpGet("{id:guid}/posts")]
    public async Task<IActionResult> Posts(Guid id, CancellationToken ct)
    {
        if (!await _guard.HasAnyAsync(User, id, PagePerms.CommentAutomations | PagePerms.UnansweredComments, ct)) return Forbid();
        var acc = await _db.InstagramAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
        if (acc is null) return NotFound();
        var row = await _db.ActionResults.AsNoTracking().FirstOrDefaultAsync(r => r.AccountId == id && r.Kind == "list_posts", ct);
        if (row is null) return Ok(new { updatedAt = (DateTime?)null, success = true, posts = Array.Empty<PostView>() });
        return Ok(new { updatedAt = row.UpdatedAt, success = row.Success, posts = row.Success ? PostsParser.Parse(row.ResultJson) : new List<PostView>() });
    }

    // Disconnect removes the page on BoxAPI's side too (irreversible there), so the UI must ask for confirmation.
    [Authorize(Policy = "OwnerOnly"), HttpDelete("{id:guid}")]
    public async Task<IActionResult> Disconnect(Guid id, CancellationToken ct)
    {
        var acc = await _db.InstagramAccounts.FirstOrDefaultAsync(a => a.Id == id, ct);   // filter keeps it in this tenant
        if (acc is null) return NotFound();
        try { await _box.DeleteAccount(acc.BoxAccountId, ct); }
        catch (BoxApiException ex) when (ex.Status == 404) { /* already gone on BoxAPI side */ }
        catch (Exception ex) when (ex is BoxApiException or HttpRequestException)
        { return StatusCode(502, new { error = "حذف پیج در BoxAPI ناموفق بود" }); }

        _db.InstagramAccounts.Remove(acc);   // automations + pending follow-ups cascade
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }
}

public record PostView(string Id, string? MediaType, string? ImageUrl, string? Permalink, string? Caption, string? Timestamp);

// The answer format of list_posts is not documented: accept an array, {"data":[..]} or {"posts":[..]} and Meta-style field names.
public static class PostsParser
{
    public static List<PostView> Parse(string? json)
    {
        var res = new List<PostView>();
        if (string.IsNullOrWhiteSpace(json)) return res;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            System.Text.Json.JsonElement arr = default;
            if (root.ValueKind == System.Text.Json.JsonValueKind.Array) arr = root;
            else if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var n in new[] { "data", "posts", "items", "media" })
                    if (root.TryGetProperty(n, out var a) && a.ValueKind == System.Text.Json.JsonValueKind.Array) { arr = a; break; }
            if (arr.ValueKind != System.Text.Json.JsonValueKind.Array) return res;
            foreach (var p in arr.EnumerateArray())
            {
                string? S(string n) => p.ValueKind == System.Text.Json.JsonValueKind.Object && p.TryGetProperty(n, out var v) && v.ValueKind != System.Text.Json.JsonValueKind.Null ? v.ToString() : null;
                var id = S("id");
                if (id is null) continue;
                var type = S("media_type");
                // VIDEO / REELS: media_url is the video file, so prefer the thumbnail for the picker
                var image = S("thumbnail_url") ?? S("cover_url") ?? S("media_url");
                res.Add(new PostView(id, type, image, S("permalink"), S("caption"), S("timestamp")));
            }
        }
        catch (System.Text.Json.JsonException) { }
        return res;
    }
}
