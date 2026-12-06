// Admin panel, part 2: connected pages, message/automation health + emergency stop, tickets, announcements,
// staff management, error log, system settings. Same rules as AdminController: IgnoreQueryFilters() everywhere.
using InstaSaaS.Application.Auth;
using InstaSaaS.Application.Settings;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace InstaSaaS.Api;

public record EmergencyInput(bool Stop, string? Reason = null);
public record HealthItem(string Key, string Name, string State, string Detail, DateTime? At);
public record PauseInput(bool Paused, string? Reason = null);
public record TicketReplyInput(string Message, string? Status);
public record TicketStatusInput(string Status);
public record NotifyInput(string Title, string Body, string Audience, string? Phone);
public record StaffInput(string Phone, AdminRole Role);
public record StaffRoleInput(AdminRole Role);
public record StaffActiveInput(bool Active);
public record SettingsInput(string SiteName, string? SupportPhone, string? SupportEmail, bool RegistrationOpen, bool TrialEnabled, int TrialDays,
    bool MaintenanceOn, string? MaintenanceText, bool SmsEnabled, bool PaymentsEnabled = true);

[ApiController, Route("api/admin")]
public class AdminOpsController : ControllerBase
{
    private const int PageSize = 30;
    private readonly AppDbContext _db;
    private readonly SystemSettingsService _settings;
    private readonly IConfiguration _cfg;
    private readonly IMemoryCache _cache;
    public AdminOpsController(AppDbContext db, SystemSettingsService settings, IConfiguration cfg, IMemoryCache cache)
    { _db = db; _settings = settings; _cfg = cfg; _cache = cache; }

    private Guid AdminId => Guid.Parse(User.FindFirst("sub")!.Value);
    private void Audit(string action, string target, string? detail = null, string? oldValue = null, string? newValue = null) =>
        _db.AdminAudits.Add(new AdminAudit { AdminUserId = AdminId, Action = action, Target = target, Detail = detail, OldValue = oldValue, NewValue = newValue });
    private static DateTime? Day(string? s, int addDays = 0) => DateTime.TryParse(s, out var d) ? DateTime.SpecifyKind(d.Date.AddDays(addDays), DateTimeKind.Utc) : null;

    // ================= connected pages =================
    // Status: Disconnected (switched off / disconnected), Problem (login expired, or an error in the last 24h), Connected.
    private static string PageStatus(bool active, DateTime? expires, bool recentError, DateTime now) =>
        !active ? "Disconnected" : (expires != null && expires < now) || recentError ? "Problem" : "Connected";

    [Authorize, AdminStaff, HttpGet("pages")]
    public async Task<IActionResult> Pages([FromQuery] string? q, [FromQuery] string? status, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow; var d1 = now.AddHours(-24);
        var accs = _db.InstagramAccounts.IgnoreQueryFilters().AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim(); var ph = PhoneNormalizer.Normalize(k) ?? k;
            var owners = _db.Tenants.IgnoreQueryFilters().Where(t => t.Owner.Phone.Contains(ph) || (t.Owner.Name != null && t.Owner.Name.Contains(k))).Select(t => t.Id);
            accs = accs.Where(a => a.Username.Contains(k) || a.InstagramUserId == k || owners.Contains(a.TenantId));
        }
        var errs = _db.Logs.IgnoreQueryFilters().Where(l => l.Status == "error" && l.CreatedAt >= d1).Select(l => l.AccountId);
        accs = status switch
        {
            "Disconnected" => accs.Where(a => !a.IsActive),
            "Problem" => accs.Where(a => a.IsActive && ((a.ExpiresAt != null && a.ExpiresAt < now) || errs.Contains(a.Id))),
            "Connected" => accs.Where(a => a.IsActive && !(a.ExpiresAt != null && a.ExpiresAt < now) && !errs.Contains(a.Id)),
            _ => accs
        };
        var total = await accs.CountAsync(ct);
        var rows = await accs.OrderByDescending(a => a.CreatedAt).Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize)
            .Select(a => new { a.Id, a.Username, a.InstagramUserId, a.IsActive, a.ExpiresAt, a.CreatedAt, a.TenantId }).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var lastAct = await _db.Logs.IgnoreQueryFilters().Where(l => ids.Contains(l.AccountId)).GroupBy(l => l.AccountId).Select(g => new { g.Key, at = g.Max(x => x.CreatedAt) }).ToDictionaryAsync(x => x.Key, x => x.at, ct);
        var recentErr = (await errs.Where(id => ids.Contains(id)).Distinct().ToListAsync(ct)).ToHashSet();
        var tids = rows.Select(r => r.TenantId).Distinct().ToList();
        var owner = await _db.Tenants.IgnoreQueryFilters().AsNoTracking().Where(t => tids.Contains(t.Id)).Select(t => new { t.Id, t.OwnerId, t.Owner.Phone, t.Owner.Name }).ToDictionaryAsync(x => x.Id, ct);
        return Ok(new
        {
            total, page, pageSize = PageSize,
            items = rows.Select(r => new
            {
                r.Id, r.Username, r.InstagramUserId, r.CreatedAt, status = PageStatus(r.IsActive, r.ExpiresAt, recentErr.Contains(r.Id), now),
                lastActivity = lastAct.TryGetValue(r.Id, out var at) ? at : (DateTime?)null,
                ownerId = owner.GetValueOrDefault(r.TenantId)?.OwnerId, ownerPhone = owner.GetValueOrDefault(r.TenantId)?.Phone, ownerName = owner.GetValueOrDefault(r.TenantId)?.Name
            })
        });
    }

    [Authorize, AdminStaff, HttpGet("pages/{id:guid}")]
    public async Task<IActionResult> PageDetail(Guid id, CancellationToken ct)
    {
        var a = await _db.InstagramAccounts.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        var now = DateTime.UtcNow;
        var logs = _db.Logs.IgnoreQueryFilters().AsNoTracking().Where(l => l.AccountId == id);
        var lastOk = await logs.Where(l => l.Status == "ok").MaxAsync(l => (DateTime?)l.CreatedAt, ct);
        var lastErr = await logs.Where(l => l.Status == "error").OrderByDescending(l => l.CreatedAt).Select(l => new { l.ErrorMessage, l.CreatedAt }).FirstOrDefaultAsync(ct);
        var owner = await _db.Tenants.IgnoreQueryFilters().AsNoTracking().Where(t => t.Id == a.TenantId).Select(t => new { t.OwnerId, t.Owner.Phone, t.Owner.Name }).FirstOrDefaultAsync(ct);
        var recentErr = lastErr != null && lastErr.CreatedAt >= now.AddHours(-24);
        return Ok(new
        {
            a.Id, a.Username, a.InstagramUserId, a.CreatedAt, a.ExpiresAt, active = a.IsActive, status = PageStatus(a.IsActive, a.ExpiresAt, recentErr, now),
            owner, lastSuccess = lastOk, lastError = lastErr, paused = a.AutomationPaused,
            automationList = await _db.Automations.IgnoreQueryFilters().AsNoTracking().Where(x => x.AccountId == id).OrderBy(x => x.Priority)
                .Select(x => new { x.Id, trigger = x.TriggerType.ToString(), x.Keywords, x.MatchAll, x.IsActive, x.AdminPaused }).ToListAsync(ct),
            automations = await _db.Automations.IgnoreQueryFilters().CountAsync(x => x.AccountId == id, ct),
            activeAutomations = await _db.Automations.IgnoreQueryFilters().CountAsync(x => x.AccountId == id && x.IsActive, ct),
            messagesSent = await logs.CountAsync(l => l.Status == "ok", ct),
            recentErrors = await logs.Where(l => l.Status == "error").OrderByDescending(l => l.CreatedAt).Take(10).Select(l => new { l.ErrorMessage, l.CreatedAt }).ToListAsync(ct)
        });
    }

    // Switches the page off in Pasokhyar (automations stop). The customer can connect it again from the app.
    [Authorize, SuperAdmin, HttpPost("pages/{id:guid}/disconnect")]
    public async Task<IActionResult> Disconnect(Guid id, CancellationToken ct)
    {
        var a = await _db.InstagramAccounts.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        Audit("page.disconnect", "@" + a.Username, null, a.IsActive ? "متصل" : "قطع", "قطع");
        a.IsActive = false;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ================= messages / automation health =================
    [Authorize, SuperAdmin, HttpGet("system")]
    public async Task<IActionResult> SystemStatus(CancellationToken ct)
    {
        var s = await _settings.GetAsync(ct);
        var today = DateTime.UtcNow.Date;
        var logs = _db.Logs.IgnoreQueryFilters().AsNoTracking().Where(l => l.CreatedAt >= today);
        return Ok(new
        {
            emergencyStop = s.EmergencyStop, stoppedAt = s.EmergencyStoppedAt, stoppedBy = s.EmergencyStoppedBy, stoppedReason = s.EmergencyReason,
            activeAutomations = await _db.Automations.IgnoreQueryFilters().CountAsync(a => a.IsActive, ct),
            okToday = await logs.CountAsync(l => l.Status == "ok", ct),
            failedToday = await logs.CountAsync(l => l.Status == "error", ct),
            skippedToday = await logs.CountAsync(l => l.Status == "skipped", ct),
            queued = await _db.QueuedEvents.CountAsync(q => q.ProcessedAt == null, ct),
            queueErrors = await _db.QueuedEvents.CountAsync(q => q.ProcessedAt != null && q.Error != null && q.Error != "cap" && q.Error != "emergency stop", ct)
        });
    }

    [Authorize, SuperAdmin, HttpPost("emergency-stop")]
    public async Task<IActionResult> EmergencyStop(EmergencyInput dto, CancellationToken ct)
    {
        var why = (dto.Reason ?? "").Trim();
        if (why.Length < 3 || why.Length > 200) return BadRequest(new { error = "علت را بنویس (۳ تا ۲۰۰ حرف)" });
        var before = await _settings.GetAsync(ct);
        var phone = await _db.Users.AsNoTracking().Where(u => u.Id == AdminId).Select(u => u.Phone).FirstAsync(ct);
        await _settings.SaveAsync(new Dictionary<string, string?>
        {
            ["EmergencyStop"] = dto.Stop ? "1" : "0",
            ["EmergencyStoppedAt"] = dto.Stop ? DateTime.UtcNow.ToString("O") : null,
            ["EmergencyStoppedBy"] = dto.Stop ? phone : null,
            ["EmergencyReason"] = dto.Stop ? why : null
        }, ct);
        Audit(dto.Stop ? "system.stop" : "system.resume", "ارسال خودکار", why, before.EmergencyStop ? "متوقف" : "فعال", dto.Stop ? "متوقف" : "فعال");
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // status: ok | error | skipped | queued
    [Authorize, SuperAdmin, HttpGet("messages")]
    public async Task<IActionResult> Messages([FromQuery] string? status, [FromQuery] string? q, [FromQuery] Guid? accountId, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var skip = (Math.Max(1, page) - 1) * PageSize;
        if (status == "queued")
        {
            var qq = _db.QueuedEvents.AsNoTracking().Where(x => x.ProcessedAt == null);
            if (accountId is Guid aid) qq = qq.Where(x => x.AccountId == aid);
            var tot = await qq.CountAsync(ct);
            var rows0 = await qq.OrderBy(x => x.AvailableAt).Skip(skip).Take(PageSize).Select(x => new { x.Id, x.Kind, x.AccountId, x.CreatedAt, x.Attempts, x.Error }).ToListAsync(ct);
            var accIds = rows0.Where(r => r.AccountId != null).Select(r => r.AccountId!.Value).ToList();
            var names = await _db.InstagramAccounts.IgnoreQueryFilters().AsNoTracking().Where(a => accIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Username, ct);
            return Ok(new { total = tot, page, pageSize = PageSize, items = rows0.Select(r => new { id = r.Id.ToString(), user = (string?)null, page = r.AccountId is Guid g ? names.GetValueOrDefault(g) : null, type = r.Kind, status = "queued", time = r.CreatedAt, error = r.Error }) });
        }
        var qry = _db.Logs.IgnoreQueryFilters().AsNoTracking().AsQueryable();
        if (status is "ok" or "error" or "skipped") qry = qry.Where(l => l.Status == status);
        if (accountId is Guid a2) qry = qry.Where(l => l.AccountId == a2);
        if (Day(from) is DateTime f) qry = qry.Where(l => l.CreatedAt >= f);
        if (Day(to, 1) is DateTime t2) qry = qry.Where(l => l.CreatedAt < t2);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim(); var ph = PhoneNormalizer.Normalize(k) ?? k;
            var tids = _db.Tenants.IgnoreQueryFilters().Where(t => t.Owner.Phone.Contains(ph) || (t.Owner.Name != null && t.Owner.Name.Contains(k))).Select(t => t.Id);
            var accs = _db.InstagramAccounts.IgnoreQueryFilters().Where(a => a.Username.Contains(k) || tids.Contains(a.TenantId)).Select(a => a.Id);
            qry = qry.Where(l => accs.Contains(l.AccountId));
        }
        var total = await qry.CountAsync(ct);
        var rows = await qry.OrderByDescending(l => l.Id).Skip(skip).Take(PageSize).ToListAsync(ct);
        var ids = rows.Select(r => r.AccountId).Distinct().ToList();
        var info = await _db.InstagramAccounts.IgnoreQueryFilters().AsNoTracking().Where(a => ids.Contains(a.Id)).Select(a => new { a.Id, a.Username, a.TenantId }).ToListAsync(ct);
        var tl = info.Select(i => i.TenantId).Distinct().ToList();
        var ownerPhone = await _db.Tenants.IgnoreQueryFilters().AsNoTracking().Where(t => tl.Contains(t.Id)).Select(t => new { t.Id, t.Owner.Phone }).ToDictionaryAsync(x => x.Id, x => x.Phone, ct);
        return Ok(new
        {
            total, page, pageSize = PageSize,
            items = rows.Select(r =>
            {
                var i = info.FirstOrDefault(x => x.Id == r.AccountId);
                return new { id = r.Id.ToString(), user = i is null ? null : ownerPhone.GetValueOrDefault(i.TenantId), page = i?.Username, accountId = r.AccountId, type = r.EventType, status = r.Status, time = r.CreatedAt, error = r.ErrorMessage };
            })
        });
    }

    // ================= pause: one page / one automation =================
    // Server-side switches checked by the automation engine, the follow-up worker and the delayed public replies.
    [Authorize, SuperAdmin, HttpPost("pages/{id:guid}/pause")]
    public async Task<IActionResult> PausePage(Guid id, PauseInput dto, CancellationToken ct)
    {
        var a = await _db.InstagramAccounts.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        Audit(dto.Paused ? "page.pause" : "page.resume", "@" + a.Username, dto.Reason, a.AutomationPaused ? "متوقف" : "فعال", dto.Paused ? "متوقف" : "فعال");
        a.AutomationPaused = dto.Paused;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize, SuperAdmin, HttpPost("automations/{id:guid}/pause")]
    public async Task<IActionResult> PauseAutomation(Guid id, PauseInput dto, CancellationToken ct)
    {
        var x = await _db.Automations.IgnoreQueryFilters().Include(a => a.Account).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (x is null) return NotFound();
        Audit(dto.Paused ? "automation.pause" : "automation.resume", $"@{x.Account.Username} · {x.Keywords}", dto.Reason, x.AdminPaused ? "متوقف" : "فعال", dto.Paused ? "متوقف" : "فعال");
        x.AdminPaused = dto.Paused;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ================= processing queue =================
    // pending | processing | failed | cancelled. "failed" = gave up after the maximum attempts.
    private IQueryable<QueuedEvent> QueueQuery(string? state, string? kind)
    {
        var now = DateTime.UtcNow;
        var q = _db.QueuedEvents.AsNoTracking().AsQueryable();
        q = state switch
        {
            "processing" => q.Where(x => x.ProcessedAt == null && x.LockedUntil != null && x.LockedUntil > now),
            "failed" => q.Where(x => x.ProcessedAt != null && x.Error != null && x.Error != "cap" && x.Error != "emergency stop" && x.Error != "cancelled"),
            "cancelled" => q.Where(x => x.Error == "cancelled"),
            _ => q.Where(x => x.ProcessedAt == null && (x.LockedUntil == null || x.LockedUntil <= now)),
        };
        if (!string.IsNullOrWhiteSpace(kind)) q = q.Where(x => x.Kind == kind);
        return q;
    }

    [Authorize, SuperAdmin, HttpGet("queue")]
    public async Task<IActionResult> Queue([FromQuery] string? state, [FromQuery] string? kind, [FromQuery] string? q, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var qry = QueueQuery(state, kind);
        if (!string.IsNullOrWhiteSpace(q)) { var k = q.Trim(); qry = qry.Where(x => x.Payload.Contains(k) || (x.Error != null && x.Error.Contains(k)) || x.Id.ToString() == k); }
        var total = await qry.CountAsync(ct);
        var rows = await qry.OrderByDescending(x => x.Id).Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize)
            .Select(x => new { x.Id, x.Kind, x.AccountId, x.CreatedAt, x.AvailableAt, x.LastAttemptAt, x.Attempts, x.Error, x.ProcessedAt }).ToListAsync(ct);
        var ids = rows.Where(r => r.AccountId != null).Select(r => r.AccountId!.Value).Distinct().ToList();
        var names = await _db.InstagramAccounts.IgnoreQueryFilters().AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Username, ct);
        var counts = new
        {
            pending = await QueueQuery("pending", null).CountAsync(ct), processing = await QueueQuery("processing", null).CountAsync(ct),
            failed = await QueueQuery("failed", null).CountAsync(ct), cancelled = await QueueQuery("cancelled", null).CountAsync(ct)
        };
        return Ok(new
        {
            total, page, pageSize = PageSize, counts, maxAttempts = InstaSaaS.Engine.EventWorker.MaxAttempts,
            items = rows.Select(r => new { r.Id, r.Kind, page = r.AccountId is Guid g ? names.GetValueOrDefault(g) : null, r.CreatedAt, r.AvailableAt, r.LastAttemptAt, r.Attempts, r.Error })
        });
    }

    // Retry a failed event. Safe against double sending: the consumers skip event ids they already handled (ProcessedEvents),
    // and a delayed public reply that was sent has no error, so it is never offered here.
    [Authorize, SuperAdmin, HttpPost("queue/{id:long}/retry")]
    public async Task<IActionResult> RetryQueued(long id, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var n = await _db.QueuedEvents.Where(x => x.Id == id && x.ProcessedAt != null && x.Error != null && x.Error != "cap" && x.Error != "emergency stop" && x.Error != "cancelled")
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProcessedAt, (DateTime?)null).SetProperty(x => x.Error, (string?)null).SetProperty(x => x.Attempts, 0)
                .SetProperty(x => x.AvailableAt, now).SetProperty(x => x.LockedUntil, (DateTime?)null), ct);
        if (n == 0) return Conflict(new { error = "این مورد قابل تلاش مجدد نیست" });
        Audit("queue.retry", $"#{id}");
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize, SuperAdmin, HttpPost("queue/retry-failed")]
    public async Task<IActionResult> RetryAllFailed(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var ids = await QueueQuery("failed", null).OrderBy(x => x.Id).Select(x => x.Id).Take(200).ToListAsync(ct);
        var n = await _db.QueuedEvents.Where(x => ids.Contains(x.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProcessedAt, (DateTime?)null).SetProperty(x => x.Error, (string?)null).SetProperty(x => x.Attempts, 0)
                .SetProperty(x => x.AvailableAt, now).SetProperty(x => x.LockedUntil, (DateTime?)null), ct);
        Audit("queue.retry_all", $"{n} مورد");
        await _db.SaveChangesAsync(ct);
        return Ok(new { retried = n });
    }

    // Only items nobody is working on can be cancelled.
    [Authorize, SuperAdmin, HttpPost("queue/{id:long}/cancel")]
    public async Task<IActionResult> CancelQueued(long id, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var n = await _db.QueuedEvents.Where(x => x.Id == id && x.ProcessedAt == null && (x.LockedUntil == null || x.LockedUntil <= now))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProcessedAt, now).SetProperty(x => x.Error, "cancelled"), ct);
        if (n == 0) return Conflict(new { error = "این مورد در حال پردازش است یا قبلاً تمام شده" });
        Audit("queue.cancel", $"#{id}");
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ================= login history =================
    [Authorize, SuperAdmin, HttpGet("logins")]
    public async Task<IActionResult> Logins([FromQuery] string? q, [FromQuery] string? result, [FromQuery] bool staffOnly = false, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var qry = _db.AuthLogs.AsNoTracking().AsQueryable();
        if (result == "ok") qry = qry.Where(l => l.Success); else if (result == "fail") qry = qry.Where(l => !l.Success);
        if (!string.IsNullOrWhiteSpace(q)) { var ph = PhoneNormalizer.Normalize(q.Trim()) ?? q.Trim(); qry = qry.Where(l => l.Phone.Contains(ph) || (l.Ip != null && l.Ip.Contains(q.Trim()))); }
        if (staffOnly)
        {
            var cfg = SuperAdminCheck.Phones(_cfg);
            var staff = _db.AdminUsers.Where(a => a.IsActive).Select(a => a.UserId);
            qry = qry.Where(l => cfg.Contains(l.Phone) || (l.UserId != null && staff.Contains(l.UserId.Value)));
        }
        var total = await qry.CountAsync(ct);
        var items = await qry.OrderByDescending(l => l.Id).Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize)
            .Select(l => new { l.Id, l.Phone, l.UserId, l.Success, l.Reason, l.Ip, l.UserAgent, l.CreatedAt }).ToListAsync(ct);
        return Ok(new { total, page, pageSize = PageSize, items });
    }

    // ================= service health =================
    [Authorize, SuperAdmin, HttpGet("health")]
    public async Task<IActionResult> Health(CancellationToken ct)
    {
        var now = DateTime.UtcNow; var day = now.AddHours(-24);
        var services = new List<HealthItem>();
        void Add(string key, string name, string state, string detail, DateTime? at = null) => services.Add(new HealthItem(key, name, state, detail, at));

        // database
        var sw = System.Diagnostics.Stopwatch.StartNew(); bool dbOk;
        try { dbOk = await _db.Database.CanConnectAsync(ct); } catch { dbOk = false; }
        sw.Stop();
        Add("db", "پایگاه داده", !dbOk ? "err" : sw.ElapsedMilliseconds > 1500 ? "warn" : "ok", dbOk ? $"پاسخ در {sw.ElapsedMilliseconds} میلی‌ثانیه" : "اتصال برقرار نشد");
        if (!dbOk) return Ok(new { overall = "err", services, queue = (object?)null });

        // queue + background worker (no heartbeat table: a stalled worker shows as old, due, unlocked items)
        var due = _db.QueuedEvents.AsNoTracking().Where(x => x.ProcessedAt == null && x.AvailableAt <= now && (x.LockedUntil == null || x.LockedUntil <= now));
        var pending = await due.CountAsync(ct);
        var oldest = await due.MinAsync(x => (DateTime?)x.AvailableAt, ct);
        var failed = await QueueQuery("failed", null).CountAsync(ct);
        var processing = await QueueQuery("processing", null).CountAsync(ct);
        var lag = oldest is null ? 0 : (int)(now - oldest.Value).TotalSeconds;
        Add("worker", "پردازشگر پیام‌ها", lag > 300 ? "err" : lag > 60 ? "warn" : "ok", pending == 0 ? "صف خالی است" : $"{pending} مورد منتظر؛ قدیمی‌ترین {lag} ثانیه است");
        Add("queue", "صف پردازش", failed > 20 ? "err" : failed > 0 ? "warn" : "ok", $"{failed} مورد ناموفق، {processing} در حال پردازش");

        // webhook: last event received from BoxAPI
        var lastEvent = await _db.QueuedEvents.AsNoTracking().Where(x => x.Kind == "IncomingEvent" || x.Kind == "EchoEvent").MaxAsync(x => (DateTime?)x.CreatedAt, ct);
        var activeAutos = await _db.Automations.IgnoreQueryFilters().CountAsync(a => a.IsActive, ct);
        var hookErrs = await _db.SystemErrors.AsNoTracking().CountAsync(e => e.Kind == ErrorKind.Webhook && e.CreatedAt >= day, ct);
        Add("webhook", "وب‌هوک اینستاگرام (BoxAPI)", hookErrs > 0 ? "warn" : lastEvent is null && activeAutos > 0 ? "warn" : "ok",
            lastEvent is null ? "هنوز رویدادی دریافت نشده" : "آخرین رویداد دریافت‌شده", lastEvent);
        if (hookErrs > 0) Add("webhook-err", "خطای وب‌هوک در ۲۴ ساعت", "warn", $"{hookErrs} خطا");

        async Task Integration(string key, string name, ErrorKind kind, bool configured, string? note = null)
        {
            if (!configured) { Add(key, name, "err", "تنظیم نشده"); return; }
            var last = await _db.SystemErrors.AsNoTracking().Where(e => e.Kind == kind && e.CreatedAt >= day).OrderByDescending(e => e.Id).Select(e => new { e.Message, e.CreatedAt }).FirstOrDefaultAsync(ct);
            var n = await _db.SystemErrors.AsNoTracking().CountAsync(e => e.Kind == kind && e.CreatedAt >= day, ct);
            Add(key, name, n == 0 ? "ok" : n >= 5 ? "err" : "warn", n == 0 ? (note ?? "بدون خطا در ۲۴ ساعت اخیر") : $"{n} خطا در ۲۴ ساعت؛ آخرین: {last!.Message}", last?.CreatedAt);
        }
        await Integration("boxapi", "BoxAPI (ارسال پیام و پیج‌ها)", ErrorKind.Send, !string.IsNullOrWhiteSpace(_cfg["BoxApi:ApiKey"]));
        await Integration("instagram", "ارتباط با اینستاگرام", ErrorKind.Instagram, true);
        await Integration("zibal", "درگاه زیبال", ErrorKind.Payment, !string.IsNullOrWhiteSpace(_cfg["Zibal:Merchant"]), _cfg["Zibal:Merchant"] == "zibal" ? "حالت آزمایشی (sandbox)" : null);
        var smsConsole = _cfg.GetValue<bool>("SmsIr:UseConsole");
        await Integration("sms", "پیامک sms.ir", ErrorKind.Sms, smsConsole || !string.IsNullOrWhiteSpace(_cfg["SmsIr:ApiKey"]), smsConsole ? "حالت توسعه: کد در لاگ سرور چاپ می‌شود" : null);

        var s = await _settings.GetAsync(ct);
        Add("send", "ارسال خودکار", s.EmergencyStop ? "err" : "ok", s.EmergencyStop ? "با «توقف اضطراری» متوقف شده" : "فعال");
        var pausedPages = await _db.InstagramAccounts.IgnoreQueryFilters().CountAsync(a => a.AutomationPaused, ct);
        if (pausedPages > 0) Add("paused", "پیج‌های متوقف‌شده", "warn", $"{pausedPages} پیج توسط مدیر متوقف شده");

        var states = services.Select(x => x.State).ToList();
        var overall = states.Contains("err") ? "err" : states.Contains("warn") ? "warn" : "ok";
        return Ok(new { overall, services, queue = new { pending, processing, failed, lagSeconds = lag } });
    }

    // ================= tickets (Support may use these) =================
    [Authorize, AdminStaff, HttpGet("tickets")]
    public async Task<IActionResult> Tickets([FromQuery] string? status, [FromQuery] string? q, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var qry = _db.Tickets.AsNoTracking().AsQueryable();
        if (Enum.TryParse<TicketStatus>(status, true, out var st)) qry = qry.Where(t => t.Status == st);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim(); var ph = PhoneNormalizer.Normalize(k) ?? k;
            var uids = _db.Users.Where(u => u.Phone.Contains(ph) || (u.Name != null && u.Name.Contains(k))).Select(u => u.Id);
            if (Guid.TryParse(k, out var gid)) qry = qry.Where(t => t.Id == gid);
            else qry = qry.Where(t => t.Subject.Contains(k) || uids.Contains(t.UserId));
        }
        var total = await qry.CountAsync(ct);
        var rows = await qry.OrderByDescending(t => t.UpdatedAt).Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize)
            .Select(t => new { t.Id, t.UserId, t.Subject, status = t.Status.ToString(), t.CreatedAt, t.UpdatedAt }).ToListAsync(ct);
        var ids = rows.Select(r => r.UserId).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Phone, u.Name }).ToDictionaryAsync(u => u.Id, ct);
        return Ok(new
        {
            total, page, pageSize = PageSize,
            items = rows.Select(r => new { r.Id, phone = users.GetValueOrDefault(r.UserId)?.Phone, name = users.GetValueOrDefault(r.UserId)?.Name, r.Subject, r.status, r.CreatedAt, lastActivity = r.UpdatedAt })
        });
    }

    [Authorize, AdminStaff, HttpGet("tickets/{id:guid}")]
    public async Task<IActionResult> TicketDetail(Guid id, CancellationToken ct)
    {
        var t = await _db.Tickets.AsNoTracking().Include(x => x.Messages).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        var u = await _db.Users.AsNoTracking().Where(x => x.Id == t.UserId).Select(x => new { x.Id, x.Phone, x.Name }).FirstOrDefaultAsync(ct);
        return Ok(new
        {
            t.Id, t.Subject, status = t.Status.ToString(), t.CreatedAt, user = u,
            messages = t.Messages.OrderBy(m => m.CreatedAt).Select(m => new { m.Id, m.FromStaff, m.Body, m.CreatedAt })
        });
    }

    [Authorize, AdminStaff, HttpPost("tickets/{id:guid}/reply")]
    public async Task<IActionResult> TicketReply(Guid id, TicketReplyInput dto, CancellationToken ct)
    {
        var body = (dto.Message ?? "").Trim();
        if (body.Length is 0 or > 4000) return BadRequest(new { error = "متن پاسخ باید بین ۱ تا ۴۰۰۰ حرف باشد" });
        var t = await _db.Tickets.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        _db.TicketMessages.Add(new TicketMessage { TicketId = t.Id, FromStaff = true, Body = body });
        t.Status = Enum.TryParse<TicketStatus>(dto.Status, true, out var st) ? st : TicketStatus.Answered;
        t.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize, AdminStaff, HttpPost("tickets/{id:guid}/status")]
    public async Task<IActionResult> TicketStatusSet(Guid id, TicketStatusInput dto, CancellationToken ct)
    {
        if (!Enum.TryParse<TicketStatus>(dto.Status, true, out var st)) return BadRequest(new { error = "وضعیت نامعتبر است" });
        var t = await _db.Tickets.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return NotFound();
        t.Status = st; t.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ================= announcements =================
    [Authorize, SuperAdmin, HttpGet("notifications")]
    public async Task<IActionResult> NotificationHistory([FromQuery] int page = 1, CancellationToken ct = default)
    {
        var rows = await _db.Notifications.AsNoTracking().OrderByDescending(n => n.CreatedAt).Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        var uids = rows.Where(r => r.TargetUserId != null).Select(r => r.TargetUserId!.Value).ToList();
        var phones = await _db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Phone, ct);
        var nids = rows.Select(x => x.Id).ToList();
        var reads = await _db.NotificationReads.Where(r => nids.Contains(r.NotificationId)).GroupBy(r => r.NotificationId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        return Ok(rows.Select(n => new { n.Id, n.Title, n.Body, n.Audience, target = n.TargetUserId is Guid g ? phones.GetValueOrDefault(g) : null, n.CreatedAt, reads = reads.GetValueOrDefault(n.Id) }));
    }

    [Authorize, SuperAdmin, HttpPost("notifications")]
    public async Task<IActionResult> Notify(NotifyInput dto, CancellationToken ct)
    {
        var title = (dto.Title ?? "").Trim(); var body = (dto.Body ?? "").Trim();
        if (title.Length is 0 or > 150) return BadRequest(new { error = "عنوان باید بین ۱ تا ۱۵۰ حرف باشد" });
        if (body.Length is 0 or > 2000) return BadRequest(new { error = "متن باید بین ۱ تا ۲۰۰۰ حرف باشد" });
        if (dto.Audience is not ("all" or "active" or "nosub" or "user")) return BadRequest(new { error = "مخاطب نامعتبر است" });
        Guid? target = null;
        if (dto.Audience == "user")
        {
            var phone = PhoneNormalizer.Normalize(dto.Phone);
            if (phone is null) return BadRequest(new { error = "شمارهٔ موبایل کاربر را درست وارد کنید" });
            target = await _db.Users.Where(u => u.Phone == phone).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
            if (target is null) return NotFound(new { error = "کاربری با این شماره پیدا نشد" });
        }
        _db.Notifications.Add(new Notification { Title = title, Body = body, Audience = dto.Audience, TargetUserId = target, CreatedBy = AdminId });
        Audit("notification.send", dto.Audience == "user" ? dto.Phone ?? "" : dto.Audience, title);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ================= staff =================
    [Authorize, SuperAdmin, HttpGet("admins")]
    public async Task<IActionResult> Admins(CancellationToken ct)
    {
        var cfgPhones = SuperAdminCheck.Phones(_cfg);
        var rows = await _db.AdminUsers.AsNoTracking().Include(a => a.User).OrderBy(a => a.CreatedAt).ToListAsync(ct);
        var list = rows.Select(a => new { userId = a.UserId, phone = a.User.Phone, name = a.User.Name, role = a.Role.ToString(), active = a.IsActive, fromConfig = false, a.CreatedAt }).ToList();
        var cfgUsers = await _db.Users.AsNoTracking().Where(u => cfgPhones.Contains(u.Phone)).ToListAsync(ct);
        var all = cfgUsers.Select(u => new { userId = u.Id, phone = u.Phone, name = u.Name, role = "SuperAdmin", active = true, fromConfig = true, CreatedAt = u.CreatedAt }).Concat(list.Where(l => !cfgPhones.Contains(l.phone)));
        return Ok(all);
    }

    [Authorize, SuperAdmin, HttpPost("admins")]
    public async Task<IActionResult> AddAdmin(StaffInput dto, CancellationToken ct)
    {
        var phone = PhoneNormalizer.Normalize(dto.Phone);
        if (phone is null) return BadRequest(new { error = "شمارهٔ موبایل نامعتبر است" });
        var u = await _db.Users.FirstOrDefaultAsync(x => x.Phone == phone, ct);
        if (u is null) return NotFound(new { error = "این شماره هنوز در پاسخیار ثبت‌نام نکرده. اول باید یک‌بار با همین شماره وارد برنامه شود." });
        if (await _db.AdminUsers.AnyAsync(a => a.UserId == u.Id, ct) || SuperAdminCheck.Phones(_cfg).Contains(phone)) return Conflict(new { error = "این شماره از قبل مدیر است" });
        _db.AdminUsers.Add(new AdminUser { UserId = u.Id, Role = dto.Role, CreatedBy = AdminId });
        Audit("admin.add", phone, null, null, dto.Role.ToString());
        await _db.SaveChangesAsync(ct);
        _cache.Remove(SuperAdminCheck.CacheKey(u.Id));
        return NoContent();
    }

    private async Task<(AdminUser? A, IActionResult? Err)> StaffTarget(Guid userId, CancellationToken ct)
    {
        if (userId == AdminId) return (null, BadRequest(new { error = "روی حساب خودت نمی‌توانی این کار را انجام بدهی" }));
        var a = await _db.AdminUsers.Include(x => x.User).FirstOrDefaultAsync(x => x.UserId == userId, ct);
        return a is null ? (null, NotFound(new { error = "این مدیر در فهرست پنل نیست (مدیرهای تنظیمات سرور از اینجا تغییر نمی‌کنند)" })) : (a, null);
    }

    // The panel must never be left without a super admin: config phones always count, otherwise at least one active DB super admin must remain.
    private async Task<IActionResult?> KeepOneSuper(AdminUser target, CancellationToken ct)
    {
        if (target.Role != AdminRole.SuperAdmin || !target.IsActive) return null;
        if (SuperAdminCheck.Phones(_cfg).Count > 0) return null;
        var others = await _db.AdminUsers.CountAsync(x => x.UserId != target.UserId && x.IsActive && x.Role == AdminRole.SuperAdmin, ct);
        return others > 0 ? null : Conflict(new { error = "این آخرین مدیر کل است. اول مدیر کل دیگری اضافه کن یا شمارهٔ مدیر را در تنظیمات سرور بگذار." });
    }

    [Authorize, SuperAdmin, HttpPut("admins/{userId:guid}/role")]
    public async Task<IActionResult> SetRole(Guid userId, StaffRoleInput dto, CancellationToken ct)
    {
        var (a, err) = await StaffTarget(userId, ct); if (a is null) return err!;
        if (dto.Role != AdminRole.SuperAdmin && await KeepOneSuper(a, ct) is { } last1) return last1;
        Audit("admin.role", a.User.Phone, null, a.Role.ToString(), dto.Role.ToString());
        a.Role = dto.Role;
        await _db.SaveChangesAsync(ct); _cache.Remove(SuperAdminCheck.CacheKey(userId));
        return NoContent();
    }

    [Authorize, SuperAdmin, HttpPost("admins/{userId:guid}/active")]
    public async Task<IActionResult> SetActive(Guid userId, StaffActiveInput dto, CancellationToken ct)
    {
        var (a, err) = await StaffTarget(userId, ct); if (a is null) return err!;
        if (!dto.Active && await KeepOneSuper(a, ct) is { } last2) return last2;
        Audit(dto.Active ? "admin.enable" : "admin.disable", a.User.Phone, null, a.IsActive ? "فعال" : "غیرفعال", dto.Active ? "فعال" : "غیرفعال");
        a.IsActive = dto.Active;
        await _db.SaveChangesAsync(ct); _cache.Remove(SuperAdminCheck.CacheKey(userId));
        return NoContent();
    }

    [Authorize, SuperAdmin, HttpDelete("admins/{userId:guid}")]
    public async Task<IActionResult> RemoveAdmin(Guid userId, CancellationToken ct)
    {
        var (a, err) = await StaffTarget(userId, ct); if (a is null) return err!;
        if (await KeepOneSuper(a, ct) is { } last3) return last3;
        Audit("admin.remove", a.User.Phone, null, a.Role.ToString(), null);
        _db.AdminUsers.Remove(a);
        await _db.SaveChangesAsync(ct); _cache.Remove(SuperAdminCheck.CacheKey(userId));
        return NoContent();
    }

    // ================= error log =================
    [Authorize, SuperAdmin, HttpGet("errors")]
    public async Task<IActionResult> Errors([FromQuery] string? kind, [FromQuery] string? state, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var qry = _db.SystemErrors.AsNoTracking().AsQueryable();
        if (Enum.TryParse<ErrorKind>(kind, true, out var k)) qry = qry.Where(e => e.Kind == k);
        if (Enum.TryParse<ErrorState>(state, true, out var s)) qry = qry.Where(e => e.State == s);
        var total = await qry.CountAsync(ct);
        var rows = await qry.OrderByDescending(e => e.Id).Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        var uids = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).ToList();
        var aids = rows.Where(r => r.AccountId != null).Select(r => r.AccountId!.Value).ToList();
        var phones = await _db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Phone, ct);
        var pages = await _db.InstagramAccounts.IgnoreQueryFilters().AsNoTracking().Where(a => aids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Username, ct);
        return Ok(new
        {
            total, page, pageSize = PageSize,
            items = rows.Select(e => new { e.Id, kind = e.Kind.ToString(), e.Message, state = e.State.ToString(), e.CreatedAt, user = e.UserId is Guid u ? phones.GetValueOrDefault(u) : null, page = e.AccountId is Guid a ? pages.GetValueOrDefault(a) : null })
        });
    }

    [Authorize, SuperAdmin, HttpPost("errors/{id:long}/reviewed")]
    public async Task<IActionResult> Reviewed(long id, CancellationToken ct)
    {
        var n = await _db.SystemErrors.Where(e => e.Id == id).ExecuteUpdateAsync(x => x.SetProperty(e => e.State, ErrorState.Reviewed), ct);
        return n == 0 ? NotFound() : NoContent();
    }

    [Authorize, SuperAdmin, HttpPost("errors/review-all")]
    public async Task<IActionResult> ReviewAll(CancellationToken ct)
    {
        await _db.SystemErrors.Where(e => e.State == ErrorState.New).ExecuteUpdateAsync(x => x.SetProperty(e => e.State, ErrorState.Reviewed), ct);
        return NoContent();
    }

    // ================= settings =================
    private static string Mask(string? s) => string.IsNullOrEmpty(s) ? "" : s.Length <= 4 ? "••••" : s[..3] + new string('•', Math.Min(8, s.Length - 3));

    [Authorize, SuperAdmin, HttpGet("settings")]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var s = await _settings.GetAsync(ct);
        var merchant = _cfg["Zibal:Merchant"];
        var lastPayErr = await _db.SystemErrors.AsNoTracking().Where(e => e.Kind == ErrorKind.Payment).OrderByDescending(e => e.Id).Select(e => new { e.Message, e.CreatedAt }).FirstOrDefaultAsync(ct);
        var lastSmsErr = await _db.SystemErrors.AsNoTracking().Where(e => e.Kind == ErrorKind.Sms).OrderByDescending(e => e.Id).Select(e => new { e.Message, e.CreatedAt }).FirstOrDefaultAsync(ct);
        return Ok(new
        {
            settings = new { s.SiteName, s.SupportPhone, s.SupportEmail, s.RegistrationOpen, s.TrialEnabled, s.TrialDays, s.MaintenanceOn, s.MaintenanceText, s.SmsEnabled, s.PaymentsEnabled },
            sms = new { provider = "sms.ir", configured = _cfg.GetValue<bool>("SmsIr:UseConsole") ? false : !string.IsNullOrWhiteSpace(_cfg["SmsIr:ApiKey"]), devConsole = _cfg.GetValue<bool>("SmsIr:UseConsole"), otpTemplateId = _cfg.GetValue<int>("SmsIr:OtpTemplateId"), lastError = lastSmsErr },
            payment = new { gateway = "zibal", merchant = Mask(merchant), sandbox = merchant == "zibal", baseUrl = _cfg["Zibal:BaseUrl"], configured = !string.IsNullOrWhiteSpace(merchant), lastError = lastPayErr }
        });
    }

    [Authorize, SuperAdmin, HttpPut("settings")]
    public async Task<IActionResult> PutSettings(SettingsInput d, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(d.SiteName) || d.SiteName.Trim().Length > 60) return BadRequest(new { error = "نام سیستم الزامی است (حداکثر ۶۰ حرف)" });
        if (d.TrialDays is < 1 or > 365) return BadRequest(new { error = "مدت Trial باید بین ۱ تا ۳۶۵ روز باشد" });
        if ((d.MaintenanceText ?? "").Length > 500) return BadRequest(new { error = "متن Maintenance حداکثر ۵۰۰ حرف باشد" });
        var old = await _settings.GetAsync(ct);
        var changes = new Dictionary<string, string?>
        {
            ["SiteName"] = d.SiteName.Trim(), ["SupportPhone"] = d.SupportPhone?.Trim(), ["SupportEmail"] = d.SupportEmail?.Trim(),
            ["RegistrationOpen"] = d.RegistrationOpen ? "1" : "0", ["TrialEnabled"] = d.TrialEnabled ? "1" : "0", ["TrialDays"] = d.TrialDays.ToString(),
            ["MaintenanceOn"] = d.MaintenanceOn ? "1" : "0", ["MaintenanceText"] = string.IsNullOrWhiteSpace(d.MaintenanceText) ? null : d.MaintenanceText.Trim(), ["SmsEnabled"] = d.SmsEnabled ? "1" : "0", ["PaymentsEnabled"] = d.PaymentsEnabled ? "1" : "0"
        };
        string Txt(string name, string? o, string? n) => o == n ? "" : $"{name}: {o} → {n}؛ ";
        string B(bool v) => v ? "روشن" : "خاموش";
        var oldT = $"{old.SiteName}|ثبت‌نام {B(old.RegistrationOpen)}|Trial {B(old.TrialEnabled)} {old.TrialDays}روز|Maintenance {B(old.MaintenanceOn)}|پیامک {B(old.SmsEnabled)}|پرداخت {B(old.PaymentsEnabled)}";
        var newT = $"{d.SiteName.Trim()}|ثبت‌نام {B(d.RegistrationOpen)}|Trial {B(d.TrialEnabled)} {d.TrialDays}روز|Maintenance {B(d.MaintenanceOn)}|پیامک {B(d.SmsEnabled)}|پرداخت {B(d.PaymentsEnabled)}";
        await _settings.SaveAsync(changes, ct);
        Audit("settings.update", "تنظیمات سیستم", Txt("تلفن", old.SupportPhone, d.SupportPhone) + Txt("ایمیل", old.SupportEmail, d.SupportEmail), oldT, newT);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }
}
