// Plan limits and features of a tenant, plus the monthly reply counter.
using System.Security.Claims;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Application.Billing;

public record Limits(string PlanName, int MaxAccounts, int MaxActiveAutomations, int? MaxRepliesPerMonth, PlanFeatures Features, int MaxTeamMembers = 10);

// The plan's terms as they were when the customer bought it. Stored on the invoice and on the tenant.
public record PlanTerms(string Name, long PriceRial, int DurationDays, int MaxInstagramAccounts, int MaxAutomations, int MaxTeamMembers,
    int? MaxRepliesPerMonth, int Features, int DiscountPercent)
{
    public static PlanTerms From(Plan p) => new(p.Name, p.PriceRial, p.DurationDays, p.MaxInstagramAccounts, p.MaxAutomations, p.MaxTeamMembers,
        p.MaxRepliesPerMonth, (int)p.Features, p.DiscountPercent);
    public static string Json(Plan p) => System.Text.Json.JsonSerializer.Serialize(From(p));
    public static PlanTerms? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<PlanTerms>(json); } catch { return null; }
    }
    public Limits ToLimits() => new(Name, MaxInstagramAccounts, MaxAutomations, MaxRepliesPerMonth, (PlanFeatures)Features, MaxTeamMembers);
}

public static class FeatureNames
{
    public static readonly (PlanFeatures Flag, string Key, string Title)[] All =
    {
        (PlanFeatures.Inbox, "Inbox", "صندوق دایرکت"),
        (PlanFeatures.UnansweredComments, "UnansweredComments", "کامنت‌های بی‌پاسخ"),
        (PlanFeatures.PageAccess, "PageAccess", "دسترسی ادمین به پیج"),
        (PlanFeatures.FollowGate, "FollowGate", "اجبار به فالو"),
        (PlanFeatures.StoryReply, "StoryReply", "پاسخ به ریپلای استوری"),
        (PlanFeatures.Showcase, "Showcase", "کارت ویترینی"),
    };
    public static List<string> Keys(PlanFeatures f) => All.Where(x => f.HasFlag(x.Flag)).Select(x => x.Key).ToList();
    public static PlanFeatures Parse(IEnumerable<string>? keys) =>
        All.Where(x => keys?.Contains(x.Key) == true).Aggregate(PlanFeatures.None, (m, x) => m | x.Flag);
    public static string Title(PlanFeatures f) => All.FirstOrDefault(x => x.Flag == f).Title ?? f.ToString();
}

public class PlanLimitsService
{
    // No trial plan row defined by the super admin yet: these apply to trials.
    public static readonly Limits TrialDefault = new("دورهٔ آزمایشی", 1, 3, null, PlanFeatures.All);

    private readonly AppDbContext _db;
    public PlanLimitsService(AppDbContext db) => _db = db;

    public async Task<Limits> ForTenantAsync(Guid tenantId, CancellationToken ct)
    {
        var t = await _db.Tenants.AsNoTracking().Include(x => x.Plan).FirstOrDefaultAsync(x => x.Id == tenantId, ct);
        return await ForAsync(t, ct);
    }

    // t must have Plan loaded.
    public async Task<Limits> ForAsync(Tenant? t, CancellationToken ct)
    {
        // A paying tenant keeps the terms it bought, even if the plan is edited afterwards.
        if (t?.PlanId is not null && PlanTerms.Parse(t.PlanSnapshot) is { } terms) return terms.ToLimits();
        var plan = t?.Plan;
        if (plan is null) plan = await _db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.IsTrialPlan, ct);
        return plan is null ? TrialDefault : new Limits(plan.Name, plan.MaxInstagramAccounts, plan.MaxAutomations, plan.MaxRepliesPerMonth, plan.Features, plan.MaxTeamMembers);
    }

    public static string Period(DateTime utc) => utc.ToString("yyyyMM");

    public async Task<int> RepliesThisMonthAsync(Guid tenantId, CancellationToken ct)
    {
        var period = Period(DateTime.UtcNow);          // must be computed outside the query: EF cannot translate our method
        return await _db.TenantUsages.AsNoTracking().Where(u => u.TenantId == tenantId && u.Period == period).Select(u => u.Replies).FirstOrDefaultAsync(ct);
    }

    // Atomic +1 (safe with parallel workers): update first, insert when the month has no row yet.
    public static async Task AddReplyAsync(AppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var period = Period(DateTime.UtcNow);
        var n = await db.TenantUsages.Where(u => u.TenantId == tenantId && u.Period == period).ExecuteUpdateAsync(s => s.SetProperty(u => u.Replies, u => u.Replies + 1), ct);
        if (n > 0) return;
        try
        {
            db.TenantUsages.Add(new TenantUsage { TenantId = tenantId, Period = period, Replies = 1 });
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {   // another worker created the row first
            db.ChangeTracker.Clear();
            await db.TenantUsages.Where(u => u.TenantId == tenantId && u.Period == period).ExecuteUpdateAsync(s => s.SetProperty(u => u.Replies, u => u.Replies + 1), ct);
        }
    }
}

// [RequireFeature(PlanFeatures.Inbox)] on a controller/action: 403 (code feature_locked) when the tenant's plan does not include it.
public class RequireFeatureAttribute : TypeFilterAttribute
{
    public RequireFeatureAttribute(PlanFeatures feature) : base(typeof(FeatureFilter)) => Arguments = new object[] { feature };
}

public class FeatureFilter : IAsyncActionFilter
{
    private readonly PlanFeatures _feature;
    private readonly PlanLimitsService _limits;
    public FeatureFilter(PlanFeatures feature, PlanLimitsService limits) { _feature = feature; _limits = limits; }

    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        if (Guid.TryParse(ctx.HttpContext.User.FindFirst("tid")?.Value, out var tid))
        {
            var l = await _limits.ForTenantAsync(tid, ctx.HttpContext.RequestAborted);
            if (!l.Features.HasFlag(_feature))
            {
                ctx.Result = new ObjectResult(new { error = $"«{FeatureNames.Title(_feature)}» در پلن فعلی شما فعال نیست. برای استفاده، پلن را ارتقا بده.", code = "feature_locked", feature = _feature.ToString() }) { StatusCode = 403 };
                return;
            }
        }
        await next();
    }
}
