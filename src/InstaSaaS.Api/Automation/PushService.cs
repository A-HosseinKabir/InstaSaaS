// Web Push: "new direct message" notifications for the people who may read that page's inbox.
using System.Net;
using System.Text.Json;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WebPush;

namespace InstaSaaS.Engine;

public class PushOptions
{
    public string PublicKey { get; set; } = "";       // VAPID keys (base64url). Empty = push is switched off.
    public string PrivateKey { get; set; } = "";
    public string Subject { get; set; } = "mailto:admin@example.com";
    public string? Proxy { get; set; }                 // optional outgoing proxy, e.g. "http://127.0.0.1:10809" when Google/Apple push servers are filtered
    public bool Enabled => !string.IsNullOrWhiteSpace(PublicKey) && !string.IsNullOrWhiteSpace(PrivateKey);
}

public class PushService
{
    private readonly AppDbContext _db;
    private readonly PushOptions _opt;
    private readonly ILogger<PushService> _log;
    public PushService(AppDbContext db, IOptions<PushOptions> opt, ILogger<PushService> log) { _db = db; _opt = opt.Value; _log = log; }

    // Everyone who may read this page's inbox: owner/admins/viewers of the tenant + delegates with the Inbox permission.
    public async Task<List<Guid>> RecipientsAsync(Guid accountId, CancellationToken ct)
    {
        var tenantId = await _db.InstagramAccounts.IgnoreQueryFilters().Where(a => a.Id == accountId).Select(a => (Guid?)a.TenantId).FirstOrDefaultAsync(ct);
        if (tenantId is null) return new();
        var members = await _db.TenantMembers.Where(m => m.TenantId == tenantId && m.Role != TenantRole.Delegate).Select(m => m.UserId).ToListAsync(ct);
        var phones = await _db.PageAccesses.IgnoreQueryFilters().Where(x => x.AccountId == accountId && (x.Perms & PagePerms.Inbox) != 0).Select(x => x.Phone).ToListAsync(ct);
        if (phones.Count > 0)
        {
            var delegates = await _db.TenantMembers.Where(m => m.TenantId == tenantId && m.Role == TenantRole.Delegate && phones.Contains(m.User.Phone)).Select(m => m.UserId).ToListAsync(ct);
            members.AddRange(delegates);
        }
        return members.Distinct().ToList();
    }

    private WebPushClient CreateClient() =>
        string.IsNullOrWhiteSpace(_opt.Proxy)
            ? new WebPushClient()
            : new WebPushClient(new HttpClient(new HttpClientHandler { Proxy = new System.Net.WebProxy(_opt.Proxy), UseProxy = true }));

    public record TestResult(string Host, bool Ok, string? Error);

    // "Send me a test notification": returns what happened per device, so a blocked push server is visible instead of silent.
    public async Task<List<TestResult>> SendTestAsync(Guid userId, CancellationToken ct)
    {
        var res = new List<TestResult>();
        if (!_opt.Enabled) return res;
        var payload = JsonSerializer.Serialize(new { title = "اعلان آزمایشی", body = "اگر این را می‌بینی، اعلان دایرکت جدید کار می‌کند ✅", url = "/dashboard/inbox", tag = "test" });
        var vapid = new VapidDetails(_opt.Subject, _opt.PublicKey, _opt.PrivateKey);
        var client = CreateClient();
        var devices = await _db.PushDevices.Where(d => d.UserId == userId).ToListAsync(ct);
        foreach (var d in devices)
        {
            var host = new Uri(d.Endpoint).Host;
            try { await client.SendNotificationAsync(new WebPush.PushSubscription(d.Endpoint, d.P256dh, d.Auth), payload, vapid); res.Add(new(host, true, null)); }
            catch (WebPushException ex) { res.Add(new(host, false, $"{(int)ex.StatusCode} {ex.Message}")); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { res.Add(new(host, false, "اتصال سرور به سرویس اعلان برقرار نشد: " + ex.Message)); }
        }
        return res;
    }

    public async Task NotifyAsync(InboxNotice n, CancellationToken ct)
    {
        if (!_opt.Enabled) return;
        var users = await RecipientsAsync(n.AccountId, ct);
        if (users.Count == 0) return;
        var devices = await _db.PushDevices.Where(d => users.Contains(d.UserId)).ToListAsync(ct);
        if (devices.Count == 0) return;

        // tag = conversation: several messages from one person replace each other instead of piling up
        var payload = JsonSerializer.Serialize(new { title = n.Title, body = n.Body, url = $"/dashboard/inbox/{n.ConversationId}", tag = n.ConversationId.ToString() });
        var vapid = new VapidDetails(_opt.Subject, _opt.PublicKey, _opt.PrivateKey);
        var client = CreateClient();
        var dead = new List<Guid>();
        foreach (var d in devices)
        {
            try { await client.SendNotificationAsync(new WebPush.PushSubscription(d.Endpoint, d.P256dh, d.Auth), payload, vapid); }
            catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound) { dead.Add(d.Id); }   // unsubscribed in the browser
            catch (Exception ex) when (ex is not OperationCanceledException)
            { _log.LogWarning("Push to one device ({Host}) failed: {Msg}", new Uri(d.Endpoint).Host, ex.Message); }
        }
        if (dead.Count > 0) await _db.PushDevices.Where(d => dead.Contains(d.Id)).ExecuteDeleteAsync(ct);
    }
}
