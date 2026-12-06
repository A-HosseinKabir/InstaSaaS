// Super admin panel API: stats, users, subscriptions, payments, plans, coupons, audit log.
// The admin's own JWT carries a tenant id, which would activate the tenant query filters, so every query here uses IgnoreQueryFilters().
using InstaSaaS.Application.Auth;
using InstaSaaS.Application.Billing;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Api;

public record PlanInput(string Name, string? Description, long PriceToman, int DurationDays, int MaxInstagramAccounts, int MaxAutomations,
    int? MaxRepliesPerMonth, List<string>? Features, int DiscountPercent, DateTime? DiscountEndsAt, bool IsActive, bool IsPublic, int SortOrder, int MaxTeamMembers = 10);
public record CouponInput(string Code, int Percent, long AmountToman, int? MaxUses, DateTime? ExpiresAt, Guid? PlanId, bool IsActive, int? MaxUsesPerTenant = null, long MinAmountToman = 0);
public record BlockInput(bool Blocked, string? Reason = null);
public record NameInput(string? Name);
public record GrantInput(Guid PlanId, int? Days, string? Reason = null);
public record ExtendInput(int Days, string? Reason = null);
public record RevokeInput(string? Reason);

[ApiController, Route("api/admin")]
public class AdminController : ControllerBase
{
    private const int PageSize = 30;
    private readonly AppDbContext _db;
    private readonly BillingService _billing;
    private readonly IConfiguration _cfg;
    public AdminController(AppDbContext db, BillingService billing, IConfiguration cfg) { _db = db; _billing = billing; _cfg = cfg; }

    private Guid AdminId => Guid.Parse(User.FindFirst("sub")!.Value);

    private void Audit(string action, string target, string? detail = null, string? oldValue = null, string? newValue = null) =>
        _db.AdminAudits.Add(new AdminAudit { AdminUserId = AdminId, Action = action, Target = target, Detail = detail, OldValue = oldValue, NewValue = newValue });

    private static string Sub(Tenant t) => $"{t.Plan?.Name ?? "بدون پلن"} / {t.SubscriptionStatus} / تا {(t.ExpireDate?.ToString("yyyy-MM-dd") ?? "—")}";

    private void SubEvent(Tenant t, Plan? plan, string action, int? days, string note, string? reason) =>
        _db.SubscriptionEvents.Add(new SubscriptionEvent
        {
            TenantId = t.Id, PlanId = plan?.Id ?? t.PlanId, PlanName = plan?.Name ?? t.Plan?.Name ?? "", Action = action, Days = days,
            ExpireAfter = t.ExpireDate, StartedAt = DateTime.UtcNow, Source = "admin", Note = note,
            AdminUserId = AdminId, Reason = reason
        });

    // Sensitive operations must say why (kept in the subscription history and in the admin log).
    private static string? Reason(string? r, out string? error)
    {
        var t = (r ?? "").Trim();
        error = t.Length < 3 ? "علت این کار را بنویس (حداقل ۳ حرف)" : t.Length > 200 ? "علت حداکثر ۲۰۰ حرف باشد" : null;
        return t;
    }

    // Any signed-in user may ask (the app uses it to show the "admin panel" link); everything else is staff-only.
    [Authorize, HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var role = await SuperAdminCheck.RoleAsync(User, HttpContext.RequestServices);
        return Ok(new { isSuperAdmin = role == AdminRole.SuperAdmin, isStaff = role != null, role = role?.ToString() });
    }

    // ---------------- dashboard ----------------
    [Authorize, SuperAdmin, HttpGet("stats")]
    public async Task<IActionResult> Stats(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var today = now.Date; var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var d7 = now.AddDays(-7); var d30 = now.AddDays(-30);
        var paid = _db.Invoices.IgnoreQueryFilters().AsNoTracking().Where(i => i.Status == InvoiceStatus.Paid && i.AmountRial > 0);
        var revenueDays = await paid.Where(i => i.CreatedAt >= d30).GroupBy(i => i.CreatedAt.Date)
            .Select(g => new { day = g.Key, rial = g.Sum(x => x.AmountRial) }).ToListAsync(ct);
        var signupDays = await _db.Users.Where(u => u.CreatedAt >= d30).GroupBy(u => u.CreatedAt.Date)
            .Select(g => new { day = g.Key, n = g.Count() }).ToListAsync(ct);
        var period = PlanLimitsService.Period(now);
        var logs = _db.Logs.IgnoreQueryFilters().AsNoTracking();
        return Ok(new
        {
            users = await _db.Users.CountAsync(ct),
            newUsersToday = await _db.Users.CountAsync(u => u.CreatedAt >= today, ct),
            newUsers7d = await _db.Users.CountAsync(u => u.CreatedAt >= d7, ct),
            blockedUsers = await _db.Users.CountAsync(u => u.IsBlocked, ct),
            tenantsPaidActive = await _db.Tenants.CountAsync(t => t.SubscriptionStatus == SubscriptionStatus.Active && t.ExpireDate > now, ct),
            tenantsTrial = await _db.Tenants.CountAsync(t => t.SubscriptionStatus == SubscriptionStatus.Trial && (t.ExpireDate == null || t.ExpireDate > now), ct),
            tenantsExpired = await _db.Tenants.CountAsync(t => t.ExpireDate != null && t.ExpireDate <= now, ct),
            pages = await _db.InstagramAccounts.IgnoreQueryFilters().CountAsync(ct),
            activeAutomations = await _db.Automations.IgnoreQueryFilters().CountAsync(a => a.IsActive, ct),
            messagesToday = await logs.CountAsync(l => l.Status == "ok" && l.CreatedAt >= today, ct),
            repliesThisMonth = await _db.TenantUsages.Where(u => u.Period == period).SumAsync(u => (int?)u.Replies, ct) ?? 0,
            revenueTodayToman = (await paid.Where(i => i.CreatedAt >= today).SumAsync(i => (long?)i.AmountRial, ct) ?? 0) / 10,
            revenueMonthToman = (await paid.Where(i => i.CreatedAt >= monthStart).SumAsync(i => (long?)i.AmountRial, ct) ?? 0) / 10,
            revenueTotalToman = (await paid.SumAsync(i => (long?)i.AmountRial, ct) ?? 0) / 10,
            revenue30dToman = (await paid.Where(i => i.CreatedAt >= d30).SumAsync(i => (long?)i.AmountRial, ct) ?? 0) / 10,
            pendingInvoices = await _db.Invoices.IgnoreQueryFilters().CountAsync(i => i.Status == InvoiceStatus.Pending && i.CreatedAt >= d7, ct),
            revenueByDay = revenueDays.OrderBy(x => x.day).Select(x => new { day = x.day.ToString("yyyy-MM-dd"), toman = x.rial / 10 }),
            signupsByDay = signupDays.OrderBy(x => x.day).Select(x => new { day = x.day.ToString("yyyy-MM-dd"), count = x.n }),
            alerts = new
            {
                disconnectedPages = await _db.InstagramAccounts.IgnoreQueryFilters().CountAsync(a => !a.IsActive || (a.ExpiresAt != null && a.ExpiresAt < now), ct),
                failedSendsToday = await logs.CountAsync(l => l.Status == "error" && l.CreatedAt >= today, ct),
                failedPayments30d = await _db.Invoices.IgnoreQueryFilters().CountAsync(i => i.Status == InvoiceStatus.Failed && i.CreatedAt >= d30, ct),
                openTickets = await _db.Tickets.CountAsync(t => t.Status == TicketStatus.Open || t.Status == TicketStatus.InReview, ct),
                newErrors = await _db.SystemErrors.CountAsync(e => e.State == ErrorState.New, ct)
            }
        });
    }

    // ---------------- users ----------------
    [Authorize, AdminStaff, HttpGet("users")]
    public async Task<IActionResult> Users([FromQuery] string? q, [FromQuery] string? filter, [FromQuery] string? sort, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var qry = _db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            var phone = PhoneNormalizer.Normalize(t) ?? t;
            if (Guid.TryParse(t, out var gid)) qry = qry.Where(u => u.Id == gid);
            else qry = qry.Where(u => u.Phone.Contains(phone) || (u.Name != null && u.Name.Contains(t)));
        }
        qry = filter switch
        {
            "active" => qry.Where(u => !u.IsBlocked && _db.Tenants.Any(t => t.OwnerId == u.Id && t.SubscriptionStatus == SubscriptionStatus.Active && t.ExpireDate > now)),
            "blocked" => qry.Where(u => u.IsBlocked),
            "nosub" => qry.Where(u => !_db.Tenants.Any(t => t.OwnerId == u.Id && t.PlanId != null)),
            "expired" => qry.Where(u => _db.Tenants.Any(t => t.OwnerId == u.Id && t.ExpireDate != null && t.ExpireDate <= now)),
            _ => qry
        };
        qry = sort == "old" ? qry.OrderBy(u => u.CreatedAt) : qry.OrderByDescending(u => u.CreatedAt);
        var total = await qry.CountAsync(ct);
        var users = await qry.Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize)
            .Select(u => new { u.Id, u.Name, u.Phone, u.CreatedAt, u.IsBlocked, u.LastActiveAt }).ToListAsync(ct);
        var ids = users.Select(u => u.Id).ToList();
        var owned = await _db.Tenants.AsNoTracking().Include(t => t.Plan).Where(t => ids.Contains(t.OwnerId)).ToListAsync(ct);
        var tids = owned.Select(t => t.Id).ToList();
        var pageCounts = await _db.InstagramAccounts.IgnoreQueryFilters().Where(a => tids.Contains(a.TenantId))
            .GroupBy(a => a.TenantId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        return Ok(new
        {
            total, page, pageSize = PageSize,
            items = users.Select(u =>
            {
                var t = owned.FirstOrDefault(x => x.OwnerId == u.Id);
                return new
                {
                    u.Id, u.Name, u.Phone, u.CreatedAt, u.IsBlocked, u.LastActiveAt,
                    tenantId = t?.Id, plan = t?.Plan?.Name, status = t?.SubscriptionStatus.ToString(), expireDate = t?.ExpireDate,
                    pages = t is null ? 0 : pageCounts.GetValueOrDefault(t.Id)
                };
            })
        });
    }

    [Authorize, AdminStaff, HttpGet("users/{id:guid}")]
    public async Task<IActionResult> User_(Guid id, [FromServices] PlanLimitsService limits, CancellationToken ct)
    {
        var isSuper = await SuperAdminCheck.IsAsync(User, HttpContext.RequestServices);
        var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return NotFound();
        var ms = await _db.TenantMembers.AsNoTracking().Include(m => m.Tenant).ThenInclude(t => t.Plan).Where(m => m.UserId == id).ToListAsync(ct);
        var now = DateTime.UtcNow;
        var tenants = new List<object>();
        foreach (var m in ms)
        {
            var t = m.Tenant;
            var l = await limits.ForAsync(t, ct);
            var accounts = await _db.InstagramAccounts.IgnoreQueryFilters().AsNoTracking().Where(a => a.TenantId == t.Id)
                .Select(a => new { a.Id, a.Username, a.InstagramUserId, a.IsActive, a.ExpiresAt, a.CreatedAt }).ToListAsync(ct);
            var history = await _db.SubscriptionEvents.AsNoTracking().Where(e => e.TenantId == t.Id).OrderByDescending(e => e.CreatedAt).Take(30)
                .Select(e => new { e.Id, e.PlanName, e.Action, e.Days, e.ExpireAfter, e.StartedAt, e.Source, e.Note, e.CreatedAt }).ToListAsync(ct);
            tenants.Add(new
            {
                tenantId = t.Id, t.Name, role = m.Role.ToString(), isOwner = t.OwnerId == id,
                plan = t.Plan?.Name, planId = t.PlanId, status = t.SubscriptionStatus.ToString(), t.ExpireDate,
                startedAt = history.FirstOrDefault(h => h.Action != "admin_revoke")?.StartedAt,
                limits = new { l.PlanName, l.MaxAccounts, l.MaxActiveAutomations, l.MaxRepliesPerMonth, l.MaxTeamMembers },
                usage = new
                {
                    accounts = accounts.Count,
                    activeAutomations = await _db.Automations.IgnoreQueryFilters().CountAsync(a => a.IsActive && a.Account.TenantId == t.Id, ct),
                    repliesThisMonth = await limits.RepliesThisMonthAsync(t.Id, ct),
                    teamMembers = await _db.TenantMembers.CountAsync(x => x.TenantId == t.Id && x.Role != TenantRole.Delegate, ct)
                },
                accounts = accounts.Select(a => new { a.Id, a.Username, a.InstagramUserId, a.IsActive, status = !a.IsActive ? "Disconnected" : a.ExpiresAt != null && a.ExpiresAt < now ? "Problem" : "Connected", a.CreatedAt }),
                history
            });
        }
        var owned = ms.Where(m => m.Tenant.OwnerId == id).Select(m => m.TenantId).ToList();
        // Support staff may see subscriptions but not money details.
        var invoices = !isSuper ? null : await _db.Invoices.IgnoreQueryFilters().AsNoTracking().Where(i => owned.Contains(i.TenantId))
            .OrderByDescending(i => i.CreatedAt).Take(20)
            .Select(i => new { i.Id, amountToman = i.AmountRial / 10, status = i.Status.ToString(), i.CreatedAt, track = i.Transactions.Select(x => x.Authority).FirstOrDefault() }).ToListAsync(ct);
        var logins = await _db.AuthLogs.AsNoTracking().Where(l => l.UserId == id || l.Phone == u.Phone).OrderByDescending(l => l.Id).Take(15)
            .Select(l => new { l.Id, l.Success, l.Reason, l.Ip, l.UserAgent, l.CreatedAt }).ToListAsync(ct);
        return Ok(new { u.Id, u.Name, u.Phone, u.CreatedAt, u.LastActiveAt, u.IsBlocked, u.BlockReason, tenants, invoices, logins });
    }

    // "Blocked" and "disabled" are one switch: the user cannot log in and every request is refused.
    [Authorize, SuperAdmin, HttpPost("users/{id:guid}/block")]
    public async Task<IActionResult> Block(Guid id, BlockInput dto, CancellationToken ct)
    {
        var u = await _db.Users.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return NotFound();
        if (SuperAdminCheck.Phones(_cfg).Contains(u.Phone) || u.Id == AdminId) return BadRequest(new { error = "این حساب را نمی‌شود مسدود کرد" });
        var why = Reason(dto.Reason, out var rerr);
        if (dto.Blocked && rerr is not null) return BadRequest(new { error = rerr });
        Audit(dto.Blocked ? "user.block" : "user.unblock", u.Phone, dto.Blocked ? why : null, u.IsBlocked ? "مسدود" : "فعال", dto.Blocked ? "مسدود" : "فعال");
        u.IsBlocked = dto.Blocked;
        u.BlockReason = dto.Blocked ? why : null;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize, SuperAdmin, HttpPut("users/{id:guid}/name")]
    public async Task<IActionResult> Rename(Guid id, NameInput dto, CancellationToken ct)
    {
        var u = await _db.Users.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return NotFound();
        var name = string.IsNullOrWhiteSpace(dto.Name) ? null : dto.Name.Trim();
        if (name is { Length: > 80 }) return BadRequest(new { error = "نام حداکثر ۸۰ حرف باشد" });
        Audit("user.rename", u.Phone, null, u.Name, name);
        u.Name = name;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---------------- subscriptions ----------------
    [Authorize, AdminStaff, HttpGet("subscriptions")]
    public async Task<IActionResult> Subscriptions([FromQuery] string? filter, [FromQuery] string? q, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow; var soon = now.AddDays(7); var d2 = now.AddDays(-2);
        var qry = _db.Tenants.AsNoTracking().Include(t => t.Plan).Include(t => t.Owner).AsQueryable();
        if (!string.IsNullOrWhiteSpace(q)) { var t0 = q.Trim(); var ph = PhoneNormalizer.Normalize(t0) ?? t0; qry = qry.Where(t => t.Owner.Phone.Contains(ph) || (t.Owner.Name != null && t.Owner.Name.Contains(t0))); }
        qry = filter switch
        {
            "active" => qry.Where(t => t.SubscriptionStatus == SubscriptionStatus.Active && t.ExpireDate > now),
            "expired" => qry.Where(t => t.ExpireDate != null && t.ExpireDate <= now),
            "expiring" => qry.Where(t => t.ExpireDate != null && t.ExpireDate > now && t.ExpireDate <= soon),
            "pending" => qry.Where(t => _db.Invoices.IgnoreQueryFilters().Any(i => i.TenantId == t.Id && i.Status == InvoiceStatus.Pending && i.CreatedAt >= d2)),
            _ => qry
        };
        var total = await qry.CountAsync(ct);
        var rows = await qry.OrderBy(t => t.ExpireDate == null).ThenBy(t => t.ExpireDate).Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        return Ok(new
        {
            total, page, pageSize = PageSize,
            items = rows.Select(t => new
            {
                tenantId = t.Id, userId = t.OwnerId, phone = t.Owner.Phone, name = t.Owner.Name, plan = t.Plan?.Name, status = t.SubscriptionStatus.ToString(), t.ExpireDate,
                daysLeft = t.ExpireDate is null ? (int?)null : (int)Math.Ceiling((t.ExpireDate.Value - now).TotalDays)
            })
        });
    }

    // Changing the plan = granting another plan.
    [Authorize, SuperAdmin, HttpPost("tenants/{id:guid}/grant")]
    public async Task<IActionResult> Grant(Guid id, GrantInput dto, CancellationToken ct)
    {
        var t = await _db.Tenants.IgnoreQueryFilters().Include(x => x.Owner).Include(x => x.Plan).FirstOrDefaultAsync(x => x.Id == id, ct);
        var p = await _db.Plans.FirstOrDefaultAsync(x => x.Id == dto.PlanId, ct);
        if (t is null || p is null) return NotFound();
        if (dto.Days is < 1 or > 3650) return BadRequest(new { error = "تعداد روز نامعتبر است" });
        var why = Reason(dto.Reason, out var rerr); if (rerr is not null) return BadRequest(new { error = rerr });
        var before = Sub(t);
        BillingService.ApplyPlan(t, p, DateTime.UtcNow, dto.Days);
        t.Plan = p;
        SubEvent(t, p, "admin_grant", dto.Days ?? p.DurationDays, $"اعطا/تغییر پلن: {why}", why);
        Audit("tenant.grant", t.Owner.Phone, $"{p.Name} / {(dto.Days ?? p.DurationDays)} روز · علت: {why}", before, Sub(t));
        await _db.SaveChangesAsync(ct);
        return Ok(new { t.ExpireDate });
    }

    [Authorize, SuperAdmin, HttpPost("tenants/{id:guid}/extend")]
    public async Task<IActionResult> Extend(Guid id, ExtendInput dto, CancellationToken ct)
    {
        var t = await _db.Tenants.IgnoreQueryFilters().Include(x => x.Owner).Include(x => x.Plan).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        if (dto.Days is < -3650 or > 3650 or 0) return BadRequest(new { error = "تعداد روز نامعتبر است" });
        var why = Reason(dto.Reason, out var rerr); if (rerr is not null) return BadRequest(new { error = rerr });
        var before = Sub(t);
        var now = DateTime.UtcNow;
        var from = t.ExpireDate is DateTime e && e > now ? e : now;
        t.ExpireDate = from.AddDays(dto.Days);
        if (t.SubscriptionStatus == SubscriptionStatus.Expired && t.ExpireDate > now) t.SubscriptionStatus = SubscriptionStatus.Active;
        SubEvent(t, null, "admin_extend", dto.Days, $"{dto.Days:+#;-#} روز: {why}", why);
        Audit("tenant.extend", t.Owner.Phone, $"{dto.Days:+#;-#} روز · علت: {why}", before, Sub(t));
        await _db.SaveChangesAsync(ct);
        return Ok(new { t.ExpireDate, status = t.SubscriptionStatus.ToString() });
    }

    [Authorize, SuperAdmin, HttpPost("tenants/{id:guid}/revoke")]
    public async Task<IActionResult> Revoke(Guid id, [FromBody] RevokeInput? dto, CancellationToken ct)
    {
        var t = await _db.Tenants.IgnoreQueryFilters().Include(x => x.Owner).Include(x => x.Plan).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        var why = Reason(dto?.Reason, out var rerr); if (rerr is not null) return BadRequest(new { error = rerr });
        var before = Sub(t);
        t.SubscriptionStatus = SubscriptionStatus.Expired;
        t.ExpireDate = DateTime.UtcNow;
        SubEvent(t, null, "admin_revoke", null, $"لغو: {why}", why);
        Audit("tenant.revoke", t.Owner.Phone, $"علت: {why}", before, Sub(t));
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---------------- payments ----------------
    // Money received but no subscription period was started for it.
    private IQueryable<Invoice> Unactivated(IQueryable<Invoice> q) =>
        q.Where(i => i.Status == InvoiceStatus.Paid && i.AmountRial > 0
            && !_db.SubscriptionEvents.Any(e => e.TenantId == i.TenantId && e.Source == "payment" && e.CreatedAt >= i.CreatedAt));

    private IQueryable<Invoice> PaymentQuery(string? status, string? q, string? from, string? to)
    {
        var qry = _db.Invoices.IgnoreQueryFilters().AsNoTracking().AsQueryable();
        if (status == "unactivated") qry = Unactivated(qry);
        else if (Enum.TryParse<InvoiceStatus>(status, true, out var st)) qry = qry.Where(i => i.Status == st);
        if (DateTime.TryParse(from, out var f)) { var fu = DateTime.SpecifyKind(f.Date, DateTimeKind.Utc); qry = qry.Where(i => i.CreatedAt >= fu); }
        if (DateTime.TryParse(to, out var tt)) { var tu = DateTime.SpecifyKind(tt.Date.AddDays(1), DateTimeKind.Utc); qry = qry.Where(i => i.CreatedAt < tu); }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var key = q.Trim(); var phone = PhoneNormalizer.Normalize(key) ?? key;
            var tids = _db.Tenants.Where(t => t.Owner.Phone.Contains(phone) || (t.Owner.Name != null && t.Owner.Name.Contains(key))).Select(t => t.Id);
            if (Guid.TryParse(key, out var gid)) qry = qry.Where(i => i.Id == gid);
            else qry = qry.Where(i => tids.Contains(i.TenantId) || i.Transactions.Any(x => x.Authority == key || x.RefId == key));
        }
        return qry;
    }

    [Authorize, SuperAdmin, HttpGet("payments")]
    public async Task<IActionResult> Payments([FromQuery] string? status, [FromQuery] string? q, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var qry = PaymentQuery(status, q, from, to);
        var total = await qry.CountAsync(ct);
        var rows = await qry.OrderByDescending(i => i.CreatedAt).Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize)
            .Select(i => new
            {
                i.Id, i.TenantId, i.PlanId, i.AmountRial, i.OriginalAmountRial, i.DiscountRial, i.DiscountCodeId, status = i.Status.ToString(), i.CreatedAt,
                track = i.Transactions.Select(x => x.Authority).FirstOrDefault(), refId = i.Transactions.Select(x => x.RefId).FirstOrDefault()
            }).ToListAsync(ct);
        var tidList = rows.Select(r => r.TenantId).Distinct().ToList();
        var owners = await _db.Tenants.IgnoreQueryFilters().AsNoTracking().Where(t => tidList.Contains(t.Id)).Select(t => new { t.Id, t.Owner.Phone, t.Owner.Name }).ToDictionaryAsync(x => x.Id, ct);
        var pids = rows.Select(r => r.PlanId).Distinct().ToList();
        var plans = await _db.Plans.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var codeIds = rows.Where(r => r.DiscountCodeId != null).Select(r => r.DiscountCodeId!.Value).ToList();
        var codes = await _db.DiscountCodes.AsNoTracking().Where(c => codeIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Code, ct);

        // simple financial report (independent of the page filters)
        var now = DateTime.UtcNow; var today = now.Date; var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var all = _db.Invoices.IgnoreQueryFilters().AsNoTracking();
        var paidQ = all.Where(i => i.Status == InvoiceStatus.Paid && i.AmountRial > 0);
        var summary = new
        {
            todayToman = (await paidQ.Where(i => i.CreatedAt >= today).SumAsync(i => (long?)i.AmountRial, ct) ?? 0) / 10,
            monthToman = (await paidQ.Where(i => i.CreatedAt >= monthStart).SumAsync(i => (long?)i.AmountRial, ct) ?? 0) / 10,
            totalToman = (await paidQ.SumAsync(i => (long?)i.AmountRial, ct) ?? 0) / 10,
            successCount = await paidQ.CountAsync(ct),
            failedCount = await all.CountAsync(i => i.Status == InvoiceStatus.Failed, ct),
            unactivatedCount = await Unactivated(all).CountAsync(ct)
        };
        return Ok(new
        {
            total, page, pageSize = PageSize, summary,
            items = rows.Select(r => new
            {
                r.Id, phone = owners.GetValueOrDefault(r.TenantId)?.Phone, name = owners.GetValueOrDefault(r.TenantId)?.Name, plan = plans.GetValueOrDefault(r.PlanId),
                amountToman = r.AmountRial / 10, originalToman = r.OriginalAmountRial / 10, discountToman = r.DiscountRial / 10,
                coupon = r.DiscountCodeId is Guid c ? codes.GetValueOrDefault(c) : null,
                r.status, r.CreatedAt, r.track, r.refId
            })
        });
    }

    [Authorize, SuperAdmin, HttpGet("payments/{id:guid}")]
    public async Task<IActionResult> PaymentDetail(Guid id, CancellationToken ct)
    {
        var i = await _db.Invoices.IgnoreQueryFilters().AsNoTracking().Include(x => x.Transactions).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return NotFound();
        var owner = await _db.Tenants.IgnoreQueryFilters().AsNoTracking().Where(t => t.Id == i.TenantId).Select(t => new { t.OwnerId, t.Owner.Phone, t.Owner.Name }).FirstOrDefaultAsync(ct);
        var plan = await _db.Plans.AsNoTracking().Where(p => p.Id == i.PlanId).Select(p => p.Name).FirstOrDefaultAsync(ct);
        return Ok(new
        {
            i.Id, status = i.Status.ToString(), i.CreatedAt, plan, owner, snapshot = i.PlanSnapshot,
            activated = i.Status != InvoiceStatus.Paid || i.AmountRial == 0 || await _db.SubscriptionEvents.AnyAsync(e => e.TenantId == i.TenantId && e.Source == "payment" && e.CreatedAt >= i.CreatedAt, ct),
            amountToman = i.AmountRial / 10, originalToman = i.OriginalAmountRial / 10, discountToman = i.DiscountRial / 10,
            transactions = i.Transactions.OrderBy(t => t.CreatedAt).Select(t => new { t.Id, t.Gateway, t.Authority, t.RefId, t.Success, t.CreatedAt, response = t.Response })
        });
    }

    // Re-checks a pending/failed payment with the gateway (e.g. the customer paid but never came back).
    [Authorize, SuperAdmin, HttpPost("payments/{id:guid}/verify")]
    public async Task<IActionResult> Reverify(Guid id, CancellationToken ct)
    {
        var track = await _db.Transactions.Where(t => t.InvoiceId == id).Select(t => t.Authority).FirstOrDefaultAsync(ct);
        if (track is null) return NotFound(new { error = "تراکنشی برای این فاکتور ثبت نشده" });
        try
        {
            var (outcome, _) = await _billing.FinalizeAsync(track, ct);
            Audit("payment.verify", id.ToString(), outcome.ToString());
            await _db.SaveChangesAsync(ct);
            return Ok(new { outcome = outcome.ToString() });
        }
        catch (Exception ex) when (ex is HttpRequestException or InstaSaaS.Infrastructure.Payment.PaymentGatewayException)
        { return StatusCode(502, new { error = "اتصال به درگاه ناموفق بود" }); }
    }

    // Starts the subscription for a payment that was received but never activated.
    [Authorize, SuperAdmin, HttpPost("payments/{id:guid}/activate")]
    public async Task<IActionResult> ActivatePaid(Guid id, CancellationToken ct)
    {
        if (!await _billing.ActivatePaidAsync(id, ct)) return Conflict(new { error = "این پرداخت یا موفق نیست یا اشتراکش قبلاً فعال شده است" });
        Audit("payment.activate", id.ToString(), "فعال‌سازی دستی اشتراک پرداخت‌شده");
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---------------- plans ----------------
    private static string? ValidatePlan(PlanInput d)
    {
        if (string.IsNullOrWhiteSpace(d.Name) || d.Name.Trim().Length > 60) return "نام پلن الزامی است (حداکثر ۶۰ حرف)";
        if (d.PriceToman < 0 || d.PriceToman > 1_000_000_000) return "قیمت نامعتبر است";
        if (d.PriceToman > 0 && d.PriceToman < 100) return "قیمت باید صفر (رایگان) یا حداقل ۱۰۰ تومان باشد";
        if (d.DurationDays is < 1 or > 3650) return "مدت پلن باید بین ۱ تا ۳۶۵۰ روز باشد";
        if (d.MaxInstagramAccounts is < 1 or > 10_000) return "تعداد پیج مجاز باید حداقل ۱ باشد";
        if (d.MaxAutomations is < 0 or > 100_000) return "تعداد اتوماسیون فعال نامعتبر است";
        if (d.MaxRepliesPerMonth is < 0) return "سقف پاسخ ماهانه نامعتبر است";
        if (d.MaxTeamMembers is < 1 or > 1000) return "تعداد اعضای تیم باید حداقل ۱ باشد";
        if (d.DiscountPercent is < 0 or > 100) return "درصد تخفیف باید بین ۰ تا ۱۰۰ باشد";
        return null;
    }

    private static void ApplyPlan(Plan p, PlanInput d)
    {
        p.Name = d.Name.Trim(); p.Description = string.IsNullOrWhiteSpace(d.Description) ? null : d.Description.Trim();
        p.PriceRial = d.PriceToman * 10; p.DurationDays = d.DurationDays;
        p.MaxInstagramAccounts = d.MaxInstagramAccounts; p.MaxAutomations = d.MaxAutomations; p.MaxRepliesPerMonth = d.MaxRepliesPerMonth; p.MaxTeamMembers = d.MaxTeamMembers;
        p.Features = FeatureNames.Parse(d.Features);
        p.DiscountPercent = d.DiscountPercent; p.DiscountEndsAt = d.DiscountPercent > 0 ? d.DiscountEndsAt : null;
        p.IsActive = d.IsActive; p.IsPublic = d.IsPublic; p.SortOrder = d.SortOrder;
    }

    private static string PlanText(Plan p) =>
        $"قیمت {p.PriceRial / 10} ت، {p.DurationDays} روز، {p.MaxInstagramAccounts} پیج، {p.MaxAutomations} اتوماسیون، پاسخ {(p.MaxRepliesPerMonth?.ToString() ?? "نامحدود")}، تیم {p.MaxTeamMembers}، امکانات {string.Join('+', FeatureNames.Keys(p.Features))}، تخفیف {p.DiscountPercent}٪، {(p.IsActive ? "فعال" : "غیرفعال")}";

    private static object PlanRow(Plan p, int tenants, int invoices) => new
    {
        p.Id, p.Name, p.Description, priceToman = p.PriceRial / 10, p.DurationDays, p.MaxInstagramAccounts, p.MaxAutomations, p.MaxRepliesPerMonth, p.MaxTeamMembers,
        features = FeatureNames.Keys(p.Features), p.DiscountPercent, p.DiscountEndsAt, p.IsActive, p.IsPublic, p.IsTrialPlan, p.SortOrder,
        finalToman = BillingService.EffectivePrice(p, DateTime.UtcNow) / 10, tenants, invoices
    };

    [Authorize, SuperAdmin, HttpGet("plans")]
    public async Task<IActionResult> Plans(CancellationToken ct)
    {
        var plans = await _db.Plans.AsNoTracking().OrderBy(p => p.SortOrder).ThenBy(p => p.PriceRial).ToListAsync(ct);
        var tc = await _db.Tenants.Where(t => t.PlanId != null).GroupBy(t => t.PlanId!.Value).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var ic = await _db.Invoices.IgnoreQueryFilters().GroupBy(i => i.PlanId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        return Ok(new
        {
            plans = plans.Select(p => PlanRow(p, tc.GetValueOrDefault(p.Id), ic.GetValueOrDefault(p.Id))),
            features = FeatureNames.All.Select(f => new { key = f.Key, title = f.Title })
        });
    }

    [Authorize, SuperAdmin, HttpPost("plans")]
    public async Task<IActionResult> CreatePlan(PlanInput dto, CancellationToken ct)
    {
        if (ValidatePlan(dto) is { } err) return BadRequest(new { error = err });
        var p = new Plan(); ApplyPlan(p, dto);
        _db.Plans.Add(p);
        Audit("plan.create", p.Name);
        await _db.SaveChangesAsync(ct);
        return Ok(PlanRow(p, 0, 0));
    }

    [Authorize, SuperAdmin, HttpPut("plans/{id:guid}")]
    public async Task<IActionResult> UpdatePlan(Guid id, PlanInput dto, CancellationToken ct)
    {
        if (ValidatePlan(dto) is { } err) return BadRequest(new { error = err });
        var p = await _db.Plans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return NotFound();
        var before = PlanText(p);
        // Customers who bought before snapshots existed: freeze their current terms now, so this edit does not change them.
        if (!p.IsTrialPlan)
        {
            var frozen = InstaSaaS.Application.Billing.PlanTerms.Json(p);
            await _db.Tenants.IgnoreQueryFilters().Where(t => t.PlanId == id && t.PlanSnapshot == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.PlanSnapshot, frozen), ct);
        }
        ApplyPlan(p, dto);
        Audit("plan.update", p.Name, null, before, PlanText(p));
        await _db.SaveChangesAsync(ct);
        return Ok(PlanRow(p, 0, 0));
    }

    // Plans that were ever sold/used can't be deleted (invoices point to them): switch them off instead.
    [Authorize, SuperAdmin, HttpDelete("plans/{id:guid}")]
    public async Task<IActionResult> DeletePlan(Guid id, CancellationToken ct)
    {
        var p = await _db.Plans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return NotFound();
        if (await _db.Tenants.AnyAsync(t => t.PlanId == id, ct) || await _db.Invoices.IgnoreQueryFilters().AnyAsync(i => i.PlanId == id, ct))
            return Conflict(new { error = "این پلن مشتری یا فاکتور دارد و حذف نمی‌شود. آن را غیرفعال کنید." });
        _db.Plans.Remove(p);
        Audit("plan.delete", p.Name);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Marks THE plan whose limits apply to free-trial users (clears the flag on the others).
    [Authorize, SuperAdmin, HttpPost("plans/{id:guid}/trial")]
    public async Task<IActionResult> SetTrial(Guid id, CancellationToken ct)
    {
        var p = await _db.Plans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return NotFound();
        foreach (var o in await _db.Plans.Where(x => x.IsTrialPlan && x.Id != id).ToListAsync(ct)) o.IsTrialPlan = false;
        p.IsTrialPlan = true;
        Audit("plan.trial", p.Name);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---------------- coupons ----------------
    private static string? ValidateCoupon(CouponInput d)
    {
        var code = (d.Code ?? "").Trim();
        if (code.Length is < 3 or > 30 || !code.All(c => char.IsLetterOrDigit(c) || c is '-' or '_')) return "کد باید ۳ تا ۳۰ حرف/عدد انگلیسی باشد";
        if ((d.Percent > 0) == (d.AmountToman > 0)) return "فقط یکی از «درصد» یا «مبلغ ثابت» را وارد کنید";
        if (d.Percent is < 0 or > 100) return "درصد باید بین ۱ تا ۱۰۰ باشد";
        if (d.AmountToman < 0) return "مبلغ نامعتبر است";
        if (d.MaxUses is < 1) return "سقف استفاده نامعتبر است";
        if (d.MaxUsesPerTenant is < 1) return "سقف استفادهٔ هر مشتری نامعتبر است";
        if (d.MinAmountToman < 0) return "حداقل مبلغ نامعتبر است";
        return null;
    }

    [Authorize, SuperAdmin, HttpGet("coupons")]
    public async Task<IActionResult> Coupons(CancellationToken ct) =>
        Ok(await _db.DiscountCodes.AsNoTracking().OrderByDescending(c => c.CreatedAt)
            .Select(c => new { c.Id, c.Code, c.Percent, amountToman = c.AmountRial / 10, c.MaxUses, c.UsedCount, c.ExpiresAt, c.PlanId, c.IsActive, c.CreatedAt, c.MaxUsesPerTenant, minAmountToman = c.MinAmountRial / 10 }).ToListAsync(ct));

    [Authorize, SuperAdmin, HttpPost("coupons")]
    public async Task<IActionResult> CreateCoupon(CouponInput dto, CancellationToken ct)
    {
        if (ValidateCoupon(dto) is { } err) return BadRequest(new { error = err });
        var code = dto.Code.Trim().ToUpperInvariant();
        if (await _db.DiscountCodes.AnyAsync(c => c.Code == code, ct)) return Conflict(new { error = "این کد قبلاً ثبت شده" });
        _db.DiscountCodes.Add(new DiscountCode { Code = code, Percent = dto.Percent, AmountRial = dto.AmountToman * 10, MaxUses = dto.MaxUses, ExpiresAt = dto.ExpiresAt, PlanId = dto.PlanId, IsActive = dto.IsActive, MaxUsesPerTenant = dto.MaxUsesPerTenant, MinAmountRial = dto.MinAmountToman * 10 });
        Audit("coupon.create", code);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize, SuperAdmin, HttpPut("coupons/{id:guid}")]
    public async Task<IActionResult> UpdateCoupon(Guid id, CouponInput dto, CancellationToken ct)
    {
        if (ValidateCoupon(dto) is { } err) return BadRequest(new { error = err });
        var c = await _db.DiscountCodes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        var code = dto.Code.Trim().ToUpperInvariant();
        if (await _db.DiscountCodes.AnyAsync(x => x.Code == code && x.Id != id, ct)) return Conflict(new { error = "این کد قبلاً ثبت شده" });
        c.Code = code; c.Percent = dto.Percent; c.AmountRial = dto.AmountToman * 10; c.MaxUses = dto.MaxUses; c.ExpiresAt = dto.ExpiresAt; c.PlanId = dto.PlanId; c.IsActive = dto.IsActive; c.MaxUsesPerTenant = dto.MaxUsesPerTenant; c.MinAmountRial = dto.MinAmountToman * 10;
        Audit("coupon.update", code);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Where a code was used (paid invoices only).
    [Authorize, SuperAdmin, HttpGet("coupons/{id:guid}/uses")]
    public async Task<IActionResult> CouponUses(Guid id, CancellationToken ct) =>
        Ok(await _db.Invoices.IgnoreQueryFilters().AsNoTracking().Where(i => i.DiscountCodeId == id && i.Status == InvoiceStatus.Paid)
            .OrderByDescending(i => i.CreatedAt).Take(100)
            .Select(i => new { i.Id, i.CreatedAt, amountToman = i.AmountRial / 10, discountToman = i.DiscountRial / 10, phone = _db.Tenants.IgnoreQueryFilters().Where(t => t.Id == i.TenantId).Select(t => t.Owner.Phone).FirstOrDefault() })
            .ToListAsync(ct));

    [Authorize, SuperAdmin, HttpDelete("coupons/{id:guid}")]
    public async Task<IActionResult> DeleteCoupon(Guid id, CancellationToken ct)
    {
        var c = await _db.DiscountCodes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        if (await _db.Invoices.IgnoreQueryFilters().AnyAsync(i => i.DiscountCodeId == id, ct))
            return Conflict(new { error = "این کد در فاکتورها استفاده شده؛ به‌جای حذف، غیرفعالش کنید." });
        _db.DiscountCodes.Remove(c);
        Audit("coupon.delete", c.Code);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---------------- audit ----------------
    [Authorize, SuperAdmin, HttpGet("audit")]
    public async Task<IActionResult> AuditLog([FromQuery] int page = 1, CancellationToken ct = default)
    {
        var rows = await _db.AdminAudits.AsNoTracking().OrderByDescending(a => a.Id).Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        var ids = rows.Select(r => r.AdminUserId).Distinct().ToList();
        var phones = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Phone, ct);
        return Ok(rows.Select(r => new { r.Id, admin = phones.GetValueOrDefault(r.AdminUserId), r.Action, r.Target, r.Detail, r.OldValue, r.NewValue, r.CreatedAt }));
    }
}
