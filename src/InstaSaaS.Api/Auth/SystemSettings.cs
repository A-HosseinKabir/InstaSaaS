// System settings edited in the admin panel + a tiny error sink. Both are singletons that open their own DB scope.
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Application.Settings;

public record AppSettings(
    string SiteName, string SupportPhone, string SupportEmail,
    bool RegistrationOpen, bool TrialEnabled, int TrialDays,
    bool MaintenanceOn, string MaintenanceText, bool SmsEnabled,
    bool EmergencyStop, DateTime? EmergencyStoppedAt, string? EmergencyStoppedBy,
    string? EmergencyReason = null, bool PaymentsEnabled = true)
{
    public static readonly AppSettings Default = new("پاسخیار", "", "", true, true, 7, false, "سیستم در حال به‌روزرسانی است. کمی بعد دوباره سر بزنید.", true, false, null, null, null, true);
}

public class SystemSettingsService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly int _defaultTrialDays;
    private AppSettings? _cache; private DateTime _cachedAt;
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(10);
    public SystemSettingsService(IServiceScopeFactory scopes, Microsoft.Extensions.Options.IOptions<Billing.BillingOptions> billing)
    { _scopes = scopes; _defaultTrialDays = billing.Value.TrialDays; }

    public async Task<AppSettings> GetAsync(CancellationToken ct = default)
    {
        if (_cache is not null && DateTime.UtcNow - _cachedAt < Ttl) return _cache;
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var d = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(x => x.Key, x => x.Value, ct);
            string S(string k, string def) => d.TryGetValue(k, out var v) && v is not null ? v : def;
            bool B(string k, bool def) => d.TryGetValue(k, out var v) && v is not null ? v == "1" : def;
            var def0 = AppSettings.Default;
            _cache = new AppSettings(S("SiteName", def0.SiteName), S("SupportPhone", ""), S("SupportEmail", ""),
                B("RegistrationOpen", true), B("TrialEnabled", true), int.TryParse(S("TrialDays", ""), out var td) ? td : _defaultTrialDays,
                B("MaintenanceOn", false), S("MaintenanceText", def0.MaintenanceText), B("SmsEnabled", true),
                B("EmergencyStop", false), DateTime.TryParse(S("EmergencyStoppedAt", ""), null, System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at : null,
                d.TryGetValue("EmergencyStoppedBy", out var by) ? by : null,
                d.TryGetValue("EmergencyReason", out var er) ? er : null, B("PaymentsEnabled", true));
            _cachedAt = DateTime.UtcNow;
        }
        catch when (_cache is not null) { /* DB hiccup: keep the last known settings */ }
        catch { return AppSettings.Default; }
        return _cache ?? AppSettings.Default;
    }

    public async Task SaveAsync(IDictionary<string, string?> changes, CancellationToken ct = default)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var (k, v) in changes)
        {
            var row = await db.SystemSettings.FirstOrDefaultAsync(x => x.Key == k, ct);
            if (row is null) db.SystemSettings.Add(new SystemSetting { Key = k, Value = v });
            else { row.Value = v; row.UpdatedAt = DateTime.UtcNow; }
        }
        await db.SaveChangesAsync(ct);
        _cache = null;
    }
}

public class ErrorSink
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ErrorSink> _log;
    public ErrorSink(IServiceScopeFactory scopes, ILogger<ErrorSink> log) { _scopes = scopes; _log = log; }

    // Never throws: error reporting must not break the thing that is already failing.
    public async Task ReportAsync(ErrorKind kind, string message, Guid? userId = null, Guid? accountId = null)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SystemErrors.Add(new SystemError { Kind = kind, Message = message.Length > 1400 ? message[..1400] : message, UserId = userId, AccountId = accountId });
            await db.SaveChangesAsync();
        }
        catch (Exception ex) { _log.LogWarning(ex, "Could not store system error"); }
    }

    // Same thing with a DbContext you already have (do not call from inside a failed SaveChanges).
    public static void Add(AppDbContext db, ErrorKind kind, string message, Guid? userId = null, Guid? accountId = null) =>
        db.SystemErrors.Add(new SystemError { Kind = kind, Message = message.Length > 1400 ? message[..1400] : message, UserId = userId, AccountId = accountId });
}
