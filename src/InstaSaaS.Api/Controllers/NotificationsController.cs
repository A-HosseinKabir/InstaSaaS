// In-app announcements for the signed-in user (sent from the admin panel).
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Api;

[ApiController, Route("api/notifications"), Authorize]
public class NotificationsController : ControllerBase
{
    private readonly AppDbContext _db;
    public NotificationsController(AppDbContext db) => _db = db;
    private Guid Uid => Guid.Parse(User.FindFirst("sub")!.Value);

    // "active" = the user owns a paid, running subscription; "nosub" = everyone else.
    private async Task<List<Notification>> MineAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var paid = await _db.Tenants.AnyAsync(t => t.OwnerId == Uid && t.SubscriptionStatus == SubscriptionStatus.Active && t.ExpireDate > now, ct);
        var uid = Uid;
        var recent = await _db.Notifications.AsNoTracking().OrderByDescending(n => n.CreatedAt).Take(100).ToListAsync(ct);
        return recent.Where(n => n.Audience == "all" || (n.Audience == "user" && n.TargetUserId == uid) || (n.Audience == "active" && paid) || (n.Audience == "nosub" && !paid)).Take(30).ToList();
    }

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var mine = await MineAsync(ct);
        var ids = mine.Select(n => n.Id).ToList();
        var uid = Uid;
        var read = (await _db.NotificationReads.Where(r => r.UserId == uid && ids.Contains(r.NotificationId)).Select(r => r.NotificationId).ToListAsync(ct)).ToHashSet();
        return Ok(new { unread = mine.Count(n => !read.Contains(n.Id)), items = mine.Select(n => new { n.Id, n.Title, n.Body, n.CreatedAt, read = read.Contains(n.Id) }) });
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> Unread(CancellationToken ct)
    {
        var mine = await MineAsync(ct);
        var ids = mine.Select(n => n.Id).ToList(); var uid = Uid;
        var read = await _db.NotificationReads.CountAsync(r => r.UserId == uid && ids.Contains(r.NotificationId), ct);
        return Ok(new { unread = Math.Max(0, mine.Count - read) });
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll(CancellationToken ct)
    {
        var mine = await MineAsync(ct);
        var uid = Uid;
        var ids = mine.Select(n => n.Id).ToList();
        var have = (await _db.NotificationReads.Where(r => r.UserId == uid && ids.Contains(r.NotificationId)).Select(r => r.NotificationId).ToListAsync(ct)).ToHashSet();
        foreach (var n in mine.Where(n => !have.Contains(n.Id))) _db.NotificationReads.Add(new NotificationRead { NotificationId = n.Id, UserId = uid });
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }
}
