// Durable event queue. Webhook events (and delayed public replies) are stored in the QueuedEvents table, so a restart,
// an IIS recycle or a crash loses nothing: the worker simply continues with whatever is still unprocessed.
// Processing is at-least-once; the consumers are idempotent (ProcessedEvents / inbox ExternalId / unique comment ids).
using System.Text.Json;
using System.Threading.Channels;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InstaSaaS.Engine;

public class AntispamOptions
{
    public int MinDelaySeconds { get; set; } = 4;               // random pause before a public comment reply (0/0 = reply immediately)
    public int MaxDelaySeconds { get; set; } = 25;
    public int PublicRepliesPerHour { get; set; } = 60;          // per Instagram page; conservative defaults, tune after beta
    public int PublicRepliesPer24h { get; set; } = 400;
}

public record PublicReplyJob(Guid AccountId, string CommentId, string Text);

public class EventQueue
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IServiceScopeFactory _scopes;
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    public EventQueue(IServiceScopeFactory scopes) => _scopes = scopes;

    public async Task EnqueueAsync(object item, CancellationToken ct = default)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.QueuedEvents.Add(new QueuedEvent { Kind = item.GetType().Name, Payload = JsonSerializer.Serialize(item, item.GetType(), Json) });
        await db.SaveChangesAsync(ct);
        _wake.Writer.TryWrite(true);
    }

    // Sleeps until something is enqueued or the timeout passes (the timeout also picks up delayed and retried items).
    public async Task WaitAsync(TimeSpan max, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(max);
        try { await _wake.Reader.ReadAsync(cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    public static object? Deserialize(string kind, string json) => kind switch
    {
        nameof(IncomingEvent) => JsonSerializer.Deserialize<IncomingEvent>(json, Json),
        nameof(EchoEvent) => JsonSerializer.Deserialize<EchoEvent>(json, Json),
        nameof(FollowResult) => JsonSerializer.Deserialize<FollowResult>(json, Json),
        nameof(PostbackEvent) => JsonSerializer.Deserialize<PostbackEvent>(json, Json),
        nameof(ActionResultEvent) => JsonSerializer.Deserialize<ActionResultEvent>(json, Json),
        "PublicReply" => JsonSerializer.Deserialize<PublicReplyJob>(json, Json),
        _ => null,
    };
}

public class EventWorker : BackgroundService
{
    public const int BatchSize = 20, MaxAttempts = 5;
    private static readonly TimeSpan LockFor = TimeSpan.FromMinutes(5), KeepProcessed = TimeSpan.FromDays(2);
    private readonly EventQueue _q;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<EventWorker> _log;
    public EventWorker(EventQueue q, IServiceScopeFactory s, ILogger<EventWorker> log) { _q = q; _scopes = s; _log = log; }

    // Side features (inbox, comments list, push) must never stop the automation for the same message.
    private async Task Side(Func<Task> act)
    {
        try { await act(); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { _log.LogError(ex, "Side task failed (inbox/comments/push)"); }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var lastClean = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var n = await RunOnceAsync(ct);
                if (DateTime.UtcNow - lastClean > TimeSpan.FromMinutes(10)) { await CleanAsync(ct); lastClean = DateTime.UtcNow; }
                if (n == 0) await _q.WaitAsync(TimeSpan.FromSeconds(2), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _log.LogError(ex, "Queue cycle failed");
                try { await Task.Delay(TimeSpan.FromSeconds(3), ct); } catch (OperationCanceledException) { break; }
            }
        }
    }

    // One batch; public so tests can run it deterministically. Returns how many items were handled.
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        var ids = await db.QueuedEvents
            .Where(x => x.ProcessedAt == null && x.AvailableAt <= now && (x.LockedUntil == null || x.LockedUntil < now))
            .OrderBy(x => x.Id).Select(x => x.Id).Take(BatchSize).ToListAsync(ct);

        var handled = 0;
        foreach (var id in ids)
        {
            var until = DateTime.UtcNow.Add(LockFor);
            var nowClaim = DateTime.UtcNow;
            // atomic claim: safe even if two app instances run
            var claimed = await db.QueuedEvents.Where(x => x.Id == id && x.ProcessedAt == null && (x.LockedUntil == null || x.LockedUntil < nowClaim))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LockedUntil, until).SetProperty(x => x.LastAttemptAt, nowClaim), ct);
            if (claimed == 0) continue;

            var row = await db.QueuedEvents.AsNoTracking().FirstAsync(x => x.Id == id, ct);
            try
            {
                await HandleAsync(row, ct);
                var done = DateTime.UtcNow;
                await db.QueuedEvents.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProcessedAt, done).SetProperty(x => x.LockedUntil, (DateTime?)null), ct);
            }
            catch (OperationCanceledException) { throw; }                       // the lock simply expires; the item is retried later
            catch (Exception ex)
            {
                _log.LogError(ex, "Queue item {Id} ({Kind}) failed", row.Id, row.Kind);
                var attempts = row.Attempts + 1;
                var err = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                if (attempts >= MaxAttempts)
                {
                    var dead = DateTime.UtcNow;
                    using (var es = _scopes.CreateScope())
                        await es.ServiceProvider.GetRequiredService<InstaSaaS.Application.Settings.ErrorSink>().ReportAsync(ErrorKind.Processing, $"{row.Kind}: {err}", accountId: row.AccountId);
                    await db.QueuedEvents.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProcessedAt, dead).SetProperty(x => x.Attempts, attempts).SetProperty(x => x.Error, err), ct);
                }
                else
                {
                    var retry = DateTime.UtcNow.AddSeconds(30 * attempts);
                    await db.QueuedEvents.Where(x => x.Id == id).ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.AvailableAt, retry).SetProperty(x => x.LockedUntil, (DateTime?)null)
                        .SetProperty(x => x.Attempts, attempts).SetProperty(x => x.Error, err), ct);
                }
            }
            handled++;
        }
        return handled;
    }

    private async Task CleanAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cutoff = DateTime.UtcNow.Subtract(KeepProcessed);
        await db.QueuedEvents.Where(x => x.ProcessedAt != null && x.ProcessedAt < cutoff).ExecuteDeleteAsync(ct);
    }

    private async Task HandleAsync(QueuedEvent row, CancellationToken ct)
    {
        var item = EventQueue.Deserialize(row.Kind, row.Payload);
        if (item is null) { _log.LogWarning("Queue item {Id}: unknown kind '{Kind}' or bad payload, dropped", row.Id, row.Kind); return; }

        using var scope = _scopes.CreateScope();
        var sp = scope.ServiceProvider;
        switch (item)
        {
            case IncomingEvent e:
                if (e.Type == TriggerType.Dm)
                {
                    InboxNotice? notice = null;
                    await Side(async () => notice = await sp.GetRequiredService<InboxService>().RecordInboundAsync(e, ct));
                    if (notice is not null) await Side(() => sp.GetRequiredService<PushService>().NotifyAsync(notice, ct));
                }
                else
                {   // comments carry the commenter's @username
                    await Side(() => sp.GetRequiredService<InboxService>().NoteUsernameAsync(e.BoxAccountId, e.SenderIgId, e.SenderUsername, ct));
                    await Side(() => sp.GetRequiredService<CommentService>().RecordAsync(e, ct));   // for the "unanswered comments" screen
                }
                await sp.GetRequiredService<AutomationProcessor>().ProcessAsync(e, ct);
                break;
            case EchoEvent echo:
                await Side(() => sp.GetRequiredService<InboxService>().RecordEchoAsync(echo, ct));
                break;
            case FollowResult f:
                await sp.GetRequiredService<FollowGateService>().ResolveAsync(f, ct);
                break;
            case ActionResultEvent ar:
                await sp.GetRequiredService<ActionResultService>().StoreAsync(ar, ct);
                break;
            case PostbackEvent pb:
                if (pb.Payload.StartsWith(ButtonPayloads.Say, StringComparison.Ordinal))
                {
                    var said = pb.Payload[ButtonPayloads.Say.Length..].Trim();
                    if (said.Length > 0)
                    {
                        var ev = new IncomingEvent(pb.ExternalEventId, pb.BoxAccountId, TriggerType.Dm, pb.SenderIgId, "", said);
                        InboxNotice? notice = null;
                        await Side(async () => notice = await sp.GetRequiredService<InboxService>().RecordInboundAsync(ev, ct));
                        if (notice is not null) await Side(() => sp.GetRequiredService<PushService>().NotifyAsync(notice, ct));
                        await sp.GetRequiredService<AutomationProcessor>().ProcessAsync(ev, ct);
                    }
                }
                else await sp.GetRequiredService<FollowGateService>().RetryAsync(pb, ct);
                break;
            case PublicReplyJob job:
                await SendPublicReplyAsync(sp, row, job, ct);
                break;
        }
    }

    // Delayed public reply: re-checks the page's hourly/daily caps at send time.
    private async Task SendPublicReplyAsync(IServiceProvider sp, QueuedEvent row, PublicReplyJob job, CancellationToken ct)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var o = sp.GetService<IOptions<AntispamOptions>>()?.Value ?? new AntispamOptions();
        var acc = await db.InstagramAccounts.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.Id == job.AccountId && a.IsActive, ct);
        if (acc is null || acc.AutomationPaused) return;
        var settings = sp.GetService<InstaSaaS.Application.Settings.SystemSettingsService>();
        if (settings is not null && (await settings.GetAsync(ct)).EmergencyStop)
        {
            await db.QueuedEvents.Where(x => x.Id == row.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Error, "emergency stop"), ct);
            return;
        }

        var hourAgo = DateTime.UtcNow.AddHours(-1); var dayAgo = DateTime.UtcNow.AddHours(-24);
        var sent = db.QueuedEvents.Where(x => x.Kind == "PublicReply" && x.AccountId == acc.Id && x.ProcessedAt != null && x.Error == null && x.Id != row.Id);
        var lastHour = await sent.CountAsync(x => x.ProcessedAt > hourAgo, ct);
        var lastDay = await sent.CountAsync(x => x.ProcessedAt > dayAgo, ct);
        if (lastHour >= o.PublicRepliesPerHour || lastDay >= o.PublicRepliesPer24h)
        {
            db.Logs.Add(new LogEntry { AccountId = acc.Id, EventType = "Comment", Status = "skipped", ErrorMessage = "سقف ارسال پاسخ عمومی (ضداسپم) پر شده؛ پاسخ زیر کامنت ارسال نشد" });
            await db.SaveChangesAsync(ct);
            await db.QueuedEvents.Where(x => x.Id == row.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Error, "cap"), ct);   // not counted as sent
            return;
        }
        await sp.GetRequiredService<IInstagramGateway>().ReplyToCommentAsync(acc, job.CommentId, job.Text, ct);
    }
}
