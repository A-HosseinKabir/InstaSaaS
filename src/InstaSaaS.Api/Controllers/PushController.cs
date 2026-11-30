// Registers / removes the caller's browser for "new direct message" notifications.
using InstaSaaS.Domain;
using InstaSaaS.Engine;
using InstaSaaS.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InstaSaaS.Api;

public record PushKeysDto(string P256dh, string Auth);
public record PushSubscribeDto(string Endpoint, PushKeysDto Keys);
public record PushUnsubscribeDto(string Endpoint);

[ApiController, Route("api/push"), Authorize(Policy = "AnyOrDelegate")]
public class PushController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly PushOptions _opt;
    private readonly PushService _push;
    public PushController(AppDbContext db, IOptions<PushOptions> opt, PushService push) { _db = db; _opt = opt.Value; _push = push; }
    private Guid Uid => Guid.Parse(User.FindFirst("sub")!.Value);

    [HttpGet("key")]
    public IActionResult Key() => Ok(new { enabled = _opt.Enabled, publicKey = _opt.Enabled ? _opt.PublicKey : null });

    [HttpPost("subscribe")]
    public async Task<IActionResult> Subscribe(PushSubscribeDto dto, CancellationToken ct)
    {
        if (!_opt.Enabled) return StatusCode(503, new { error = "اعلان‌ها روی سرور فعال نیست" });
        var ep = dto.Endpoint?.Trim() ?? "";
        if (!Uri.TryCreate(ep, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || ep.Length > 450
            || string.IsNullOrWhiteSpace(dto.Keys?.P256dh) || string.IsNullOrWhiteSpace(dto.Keys?.Auth)
            || dto.Keys.P256dh.Length > 200 || dto.Keys.Auth.Length > 100)
            return BadRequest(new { error = "اطلاعات اشتراک نامعتبر است" });

        var d = await _db.PushDevices.FirstOrDefaultAsync(x => x.Endpoint == ep, ct);
        if (d is null) { d = new PushDevice { Endpoint = ep }; _db.PushDevices.Add(d); }
        d.UserId = Uid; d.P256dh = dto.Keys.P256dh; d.Auth = dto.Keys.Auth;     // a shared device follows whoever is logged in now
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("test")]
    public async Task<IActionResult> Test(CancellationToken ct)
    {
        if (!_opt.Enabled) return StatusCode(503, new { error = "اعلان‌ها روی سرور فعال نیست" });
        var r = await _push.SendTestAsync(Uid, ct);
        return Ok(new { devices = r.Count, results = r.Select(x => new { x.Host, x.Ok, x.Error }) });
    }

    [HttpPost("unsubscribe")]
    public async Task<IActionResult> Unsubscribe(PushUnsubscribeDto dto, CancellationToken ct)
    {
        await _db.PushDevices.Where(x => x.Endpoint == dto.Endpoint && x.UserId == Uid).ExecuteDeleteAsync(ct);
        return NoContent();
    }
}
