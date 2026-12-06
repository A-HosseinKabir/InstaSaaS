// Maintenance mode + public site info (no login needed).
using InstaSaaS.Application.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InstaSaaS.Api;

public class MaintenanceMiddleware
{
    private static readonly string[] Open = { "/api/webhooks", "/health", "/media", "/api/auth", "/api/admin", "/api/public", "/api/billing/callback", "/api/accounts/callback", "/swagger" };
    private readonly RequestDelegate _next;
    public MaintenanceMiddleware(RequestDelegate next) => _next = next;

    public async Task Invoke(HttpContext ctx, SystemSettingsService settings)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (path.StartsWith("/api", StringComparison.OrdinalIgnoreCase) && !Open.Any(o => path.StartsWith(o, StringComparison.OrdinalIgnoreCase)))
        {
            var s = await settings.GetAsync(ctx.RequestAborted);
            if (s.MaintenanceOn)
            {
                ctx.Response.StatusCode = 503;
                await ctx.Response.WriteAsJsonAsync(new { error = s.MaintenanceText, maintenance = true });
                return;
            }
        }
        await _next(ctx);
    }
}

[ApiController, Route("api/public")]
public class PublicController : ControllerBase
{
    [AllowAnonymous, HttpGet("settings")]
    public async Task<IActionResult> Get([FromServices] SystemSettingsService settings, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return Ok(new { s.SiteName, s.SupportPhone, s.SupportEmail, s.RegistrationOpen, s.MaintenanceOn, s.MaintenanceText });
    }
}
