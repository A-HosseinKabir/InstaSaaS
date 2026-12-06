// Admin access. Roles: SuperAdmin (everything) and Support (read users/subscriptions/pages + answer tickets).
// Phones in config "SuperAdmin:Phones" are always super admins; more staff is managed in the panel (AdminUsers table).
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace InstaSaaS.Application.Auth;

public static class SuperAdminCheck
{
    public static HashSet<string> Phones(IConfiguration cfg) =>
        (cfg.GetSection("SuperAdmin:Phones").Get<string[]>() ?? Array.Empty<string>())
            .Select(p => PhoneNormalizer.Normalize(p)).Where(p => p != null).Select(p => p!).ToHashSet();

    public static string CacheKey(Guid uid) => $"sa:{uid}";

    // null = not staff. Cached 30s (the admin panel invalidates the key when roles change).
    public static async Task<AdminRole?> RoleAsync(System.Security.Claims.ClaimsPrincipal user, IServiceProvider sp)
    {
        if (!Guid.TryParse(user.FindFirst("sub")?.Value, out var uid)) return null;
        var cache = sp.GetRequiredService<IMemoryCache>();
        var r = await cache.GetOrCreateAsync(CacheKey(uid), async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
            var db = sp.GetRequiredService<AppDbContext>();
            var u = await db.Users.AsNoTracking().Where(x => x.Id == uid && !x.IsBlocked).Select(x => x.Phone).FirstOrDefaultAsync();
            if (u is null) return 0;
            if (Phones(sp.GetRequiredService<IConfiguration>()).Contains(u)) return (int)AdminRole.SuperAdmin;
            var a = await db.AdminUsers.AsNoTracking().Where(x => x.UserId == uid && x.IsActive).Select(x => (int?)x.Role).FirstOrDefaultAsync();
            return a ?? 0;
        });
        return r == 0 ? null : (AdminRole)r;
    }

    public static async Task<bool> IsAsync(System.Security.Claims.ClaimsPrincipal user, IServiceProvider sp) =>
        await RoleAsync(user, sp) == AdminRole.SuperAdmin;
}

public class SuperAdminAttribute : TypeFilterAttribute
{
    public SuperAdminAttribute() : base(typeof(AdminFilter)) { Arguments = new object[] { true }; }
}

// Any staff role (SuperAdmin or Support).
public class AdminStaffAttribute : TypeFilterAttribute
{
    public AdminStaffAttribute() : base(typeof(AdminFilter)) { Arguments = new object[] { false }; }
}

public class AdminFilter : IAsyncAuthorizationFilter
{
    private readonly bool _superOnly;
    public AdminFilter(bool superOnly) => _superOnly = superOnly;
    public async Task OnAuthorizationAsync(AuthorizationFilterContext ctx)
    {
        if (ctx.HttpContext.User.Identity?.IsAuthenticated != true) { ctx.Result = new UnauthorizedResult(); return; }
        var role = await SuperAdminCheck.RoleAsync(ctx.HttpContext.User, ctx.HttpContext.RequestServices);
        // Admin sessions are shorter than normal ones: the token must be younger than Admin:SessionHours (default 12).
        if (role is not null && long.TryParse(ctx.HttpContext.User.FindFirst("iat")?.Value, out var iat))
        {
            var hours = ctx.HttpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue("Admin:SessionHours", 12);
            if (DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(iat) > TimeSpan.FromHours(hours))
            { ctx.Result = new ObjectResult(new { error = "نشست مدیریت منقضی شده؛ دوباره وارد شوید.", code = "admin_session_expired" }) { StatusCode = 401 }; return; }
        }
        if (role is null) ctx.Result = new NotFoundResult();                                  // 404: hide the panel's existence
        else if (_superOnly && role != AdminRole.SuperAdmin) ctx.Result = new ObjectResult(new { error = "این بخش فقط برای مدیر کل است." }) { StatusCode = 403 };
    }
}
