// "Admin access" for one page: the owner gives another person (by phone) limited access without sharing any password.
// The person gets a normal SMS invite, must accept it, and then sees ONLY this page and ONLY the permitted features.
using InstaSaaS.Application.Auth;
using InstaSaaS.Application.Billing;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace InstaSaaS.Api;

public record PageAccessDto(string Name, string? Phone, List<string> Perms);

[ApiController, Route("api/accounts/{accountId:guid}/access"), Authorize(Policy = "OwnerOnly"), RequireFeature(PlanFeatures.PageAccess)]
public class PageAccessController : ControllerBase
{
    private const int MaxMembers = 10, InviteValidDays = 7;
    public static readonly (string Key, PagePerms Flag)[] Keys =
    {
        ("DmAutomations", PagePerms.DmAutomations), ("CommentAutomations", PagePerms.CommentAutomations),
        ("Inbox", PagePerms.Inbox), ("UnansweredComments", PagePerms.UnansweredComments),
    };

    private readonly AppDbContext _db;
    private readonly ISmsSender _sms;
    private readonly IMemoryCache _cache;
    private readonly ILogger<PageAccessController> _log;
    public PageAccessController(AppDbContext db, ISmsSender sms, IMemoryCache cache, ILogger<PageAccessController> log) { _db = db; _sms = sms; _cache = cache; _log = log; }

    private Guid Tid => Guid.Parse(User.FindFirst("tid")!.Value);
    private Guid Uid => Guid.Parse(User.FindFirst("sub")!.Value);

    private static PagePerms ParsePerms(IEnumerable<string>? keys) =>
        Keys.Where(k => keys?.Contains(k.Key) == true).Aggregate(PagePerms.None, (m, k) => m | k.Flag);
    private static List<string> PermKeys(PagePerms p) => Keys.Where(k => p.HasFlag(k.Flag)).Select(k => k.Key).ToList();

    private async Task<bool> OwnsAsync(Guid accountId, CancellationToken ct) => await _db.InstagramAccounts.AnyAsync(a => a.Id == accountId, ct);

    [HttpGet]
    public async Task<IActionResult> List(Guid accountId, CancellationToken ct)
    {
        if (!await OwnsAsync(accountId, ct)) return NotFound(new { error = "پیج پیدا نشد" });
        var rows = await _db.PageAccesses.AsNoTracking().Where(x => x.AccountId == accountId).OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var phones = rows.Select(r => r.Phone).ToList();
        var joined = await _db.TenantMembers.AsNoTracking().Where(m => m.TenantId == Tid && phones.Contains(m.User.Phone)).Select(m => m.User.Phone).ToListAsync(ct);
        return Ok(rows.Select(r => new { r.Id, r.Name, r.Phone, perms = PermKeys(r.Perms), joined = joined.Contains(r.Phone), r.CreatedAt }));
    }

    [HttpPost]
    public async Task<IActionResult> Create(Guid accountId, PageAccessDto dto, CancellationToken ct)
    {
        if (!await OwnsAsync(accountId, ct)) return NotFound(new { error = "پیج پیدا نشد" });
        var name = dto.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 60) return BadRequest(new { error = "نام ادمین باید ۱ تا ۶۰ کاراکتر باشد" });
        var phone = PhoneNormalizer.Normalize(dto.Phone ?? "");
        if (phone is null) return BadRequest(new { error = "شماره موبایل نامعتبر است" });
        var perms = ParsePerms(dto.Perms);
        if (perms == PagePerms.None) return BadRequest(new { error = "حداقل یک دسترسی را انتخاب کن" });

        if (await _db.PageAccesses.AnyAsync(x => x.AccountId == accountId && x.Phone == phone, ct))
            return Conflict(new { error = "برای این شماره قبلاً دسترسی ثبت شده است" });

        var target = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Phone == phone, ct);
        var member = target is null ? null : await _db.TenantMembers.AsNoTracking().FirstOrDefaultAsync(m => m.TenantId == Tid && m.UserId == target.Id, ct);
        if (member is not null && member.Role != TenantRole.Delegate)
            return Conflict(new { error = "این شخص عضو تیم است و از قبل دسترسی گسترده‌تری دارد" });

        var now = DateTime.UtcNow;
        if (member is null)
        {
            var inv = await _db.TenantInvites.FirstOrDefaultAsync(i => i.TenantId == Tid && i.Phone == phone && i.AcceptedAt == null, ct);
            if (inv is null)
            {
                var members = await _db.TenantMembers.CountAsync(m => m.TenantId == Tid, ct);
                var pending = await _db.TenantInvites.CountAsync(i => i.TenantId == Tid && i.AcceptedAt == null && i.ExpiresAt > now, ct);
                if (members + pending >= MaxMembers) return StatusCode(429, new { code = "plan_limit", error = $"حداکثر {MaxMembers} عضو (به‌همراه دعوت‌های باز) مجاز است" });
                inv = new TenantInvite { TenantId = Tid, Phone = phone };
                _db.TenantInvites.Add(inv);
            }
            inv.Role = TenantRole.Delegate;
            inv.ExpiresAt = now.AddDays(InviteValidDays);
        }
        var row = new PageAccess { AccountId = accountId, Name = name, Phone = phone, Perms = perms };
        _db.Entry(row).State = EntityState.Added;
        await _db.SaveChangesAsync(ct);

        if (member is null)
        {
            try
            {
                var me = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == Uid, ct);
                await _sms.SendInviteAsync(phone, TeamController.Mask(me.Phone), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Page access SMS failed for {Phone}", TeamController.Mask(phone)); }
        }
        return Ok(new { row.Id });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid accountId, Guid id, PageAccessDto dto, CancellationToken ct)
    {
        var row = await _db.PageAccesses.FirstOrDefaultAsync(x => x.Id == id && x.AccountId == accountId, ct);
        if (row is null) return NotFound();
        var name = dto.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 60) return BadRequest(new { error = "نام ادمین باید ۱ تا ۶۰ کاراکتر باشد" });
        var perms = ParsePerms(dto.Perms);
        if (perms == PagePerms.None) return BadRequest(new { error = "حداقل یک دسترسی را انتخاب کن" });
        row.Name = name; row.Perms = perms;                                   // the phone number can't change: delete and add again instead
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Remove(Guid accountId, Guid id, CancellationToken ct)
    {
        var row = await _db.PageAccesses.FirstOrDefaultAsync(x => x.Id == id && x.AccountId == accountId, ct);
        if (row is null) return NotFound();
        var phone = row.Phone;
        _db.PageAccesses.Remove(row);
        await _db.SaveChangesAsync(ct);

        // Last page for this person -> remove the delegate membership / pending invite too, so access ends immediately.
        if (!await _db.PageAccesses.AnyAsync(x => x.Phone == phone, ct))
        {
            var uid = await _db.Users.AsNoTracking().Where(u => u.Phone == phone).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
            if (uid is not null)
            {
                await _db.TenantMembers.Where(m => m.TenantId == Tid && m.UserId == uid && m.Role == TenantRole.Delegate).ExecuteDeleteAsync(ct);
                _cache.Remove($"m:{Tid}:{uid}");
            }
            await _db.TenantInvites.Where(i => i.TenantId == Tid && i.Phone == phone && i.Role == TenantRole.Delegate && i.AcceptedAt == null).ExecuteDeleteAsync(ct);
        }
        return NoContent();
    }
}
