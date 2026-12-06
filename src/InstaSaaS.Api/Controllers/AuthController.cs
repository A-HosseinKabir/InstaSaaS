using InstaSaaS.Application.Auth;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace InstaSaaS.Api;

public record RequestOtpDto(string Phone);
public record VerifyOtpDto(string Phone, string Code);

[ApiController, Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly OtpAuthService _auth;
    public AuthController(OtpAuthService auth) => _auth = auth;

    [HttpPost("request-otp"), EnableRateLimiting("otp")]
    public async Task<IActionResult> RequestOtp(RequestOtpDto dto, CancellationToken ct)
    {
        await _auth.RequestOtpAsync(dto.Phone, ct);
        return Ok(new { message = "کد ارسال شد" });
    }

    [HttpPost("verify-otp"), EnableRateLimiting("otp")]
    public async Task<IActionResult> Verify(VerifyOtpDto dto, [FromServices] AppDbContext db, CancellationToken ct)
    {
        var phone = PhoneNormalizer.Normalize(dto.Phone) ?? (dto.Phone ?? "");
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        var ua = Request.Headers.UserAgent.ToString();
        async Task Log(bool ok, string? reason)
        {
            try
            {   // history must never break the login itself; the code itself is never stored
                var uid = await db.Users.Where(u => u.Phone == phone).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(CancellationToken.None);
                db.AuthLogs.Add(new AuthLog { UserId = uid, Phone = phone.Length > 20 ? phone[..20] : phone, Success = ok, Reason = reason, Ip = ip, UserAgent = ua.Length > 300 ? ua[..300] : ua });
                await db.SaveChangesAsync(CancellationToken.None);
            }
            catch { /* ignore */ }
        }
        try
        {
            var token = await _auth.VerifyOtpAsync(dto.Phone, dto.Code, ct);
            await Log(true, null);
            return Ok(new { token });
        }
        catch (AuthException ex) { await Log(false, ex.Message); throw; }
    }

    [Authorize, HttpGet("me")]
    public IActionResult Me() => Ok(User.Claims.Select(c => new { c.Type, c.Value }));
}

public class ErrorMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorMiddleware> _log;
    public ErrorMiddleware(RequestDelegate next, ILogger<ErrorMiddleware> log) { _next = next; _log = log; }

    public async Task Invoke(HttpContext ctx)
    {
        try { await _next(ctx); }
        catch (AuthException ex)
        {
            ctx.Response.StatusCode = ex.Status;
            await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { /* client went away */ }
        catch (Exception ex)
        {
            _log.LogError(ex, "Unhandled error");
            await (ctx.RequestServices.GetService<InstaSaaS.Application.Settings.ErrorSink>()?.ReportAsync(ErrorKind.Processing, $"{ctx.Request.Method} {ctx.Request.Path}: {ex.GetType().Name}: {ex.Message}") ?? Task.CompletedTask);
            if (ctx.Response.HasStarted) throw;
            ctx.Response.StatusCode = 500;
            await ctx.Response.WriteAsJsonAsync(new { error = "خطای داخلی سرور" });
        }
    }
}
