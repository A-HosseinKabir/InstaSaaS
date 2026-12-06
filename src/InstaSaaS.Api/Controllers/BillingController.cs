using InstaSaaS.Application.Billing;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using InstaSaaS.Infrastructure.Payment;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InstaSaaS.Api;

public record CheckoutDto(Guid PlanId, string? Code = null);

[ApiController, Route("api/billing")]
public class BillingController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly BillingService _billing;
    private readonly BillingOptions _opt;
    public BillingController(AppDbContext db, BillingService billing, IOptions<BillingOptions> opt)
    { _db = db; _billing = billing; _opt = opt.Value; }

    private static object PlanView(Plan p, DateTime now)
    {
        var eff = BillingService.EffectivePrice(p, now);
        return new
        {
            p.Id, p.Name, p.Description, p.DurationDays, p.MaxInstagramAccounts, p.MaxAutomations, p.MaxRepliesPerMonth,
            features = FeatureNames.Keys(p.Features),
            p.PriceRial, PriceToman = p.PriceRial / 10,
            FinalRial = eff, FinalToman = eff / 10,
            DiscountPercent = eff < p.PriceRial ? p.DiscountPercent : 0, DiscountEndsAt = eff < p.PriceRial ? p.DiscountEndsAt : null
        };
    }

    [AllowAnonymous, HttpGet("plans")]
    public async Task<IActionResult> Plans(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var plans = await _db.Plans.AsNoTracking().Where(p => p.IsActive && p.IsPublic && !p.IsTrialPlan)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.PriceRial).ToListAsync(ct);
        return Ok(new
        {
            plans = plans.Select(p => PlanView(p, now)),
            features = FeatureNames.All.Select(f => new { key = f.Key, title = f.Title })
        });
    }

    // Price preview with an optional coupon code (the real price is recomputed again at checkout).
    [Authorize(Policy = "AnyMember"), HttpGet("quote")]
    public async Task<IActionResult> Quote([FromQuery] Guid planId, [FromQuery] string? code, CancellationToken ct)
    {
        try
        {
            var (_, q) = await _billing.QuoteAsync(planId, code, ct, Guid.TryParse(User.FindFirst("tid")?.Value, out var qt) ? qt : null);
            return Ok(new { original = q.Original, planDiscount = q.PlanDiscount, couponDiscount = q.CouponDiscount, final = q.Final, finalToman = q.Final / 10, couponError = q.CouponError });
        }
        catch (BillingException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [Authorize(Policy = "AnyMember"), HttpGet("subscription")]
    public async Task<IActionResult> Subscription([FromServices] PlanLimitsService limits, CancellationToken ct)
    {
        var tid = Guid.Parse(User.FindFirst("tid")!.Value);
        var t = await _db.Tenants.AsNoTracking().Include(x => x.Plan).FirstAsync(x => x.Id == tid, ct);
        var daysLeft = t.ExpireDate is null ? (int?)null : Math.Max(0, (int)Math.Ceiling((t.ExpireDate.Value - DateTime.UtcNow).TotalDays));
        var l = await limits.ForAsync(t, ct);
        var usage = new
        {
            accounts = await _db.InstagramAccounts.CountAsync(ct),
            activeAutomations = await _db.Automations.CountAsync(a => a.IsActive, ct),
            repliesThisMonth = await limits.RepliesThisMonthAsync(tid, ct)
        };
        return Ok(new
        {
            status = t.SubscriptionStatus.ToString(), plan = t.Plan?.Name, t.ExpireDate, daysLeft,
            limits = new { planName = l.PlanName, maxAccounts = l.MaxAccounts, maxActiveAutomations = l.MaxActiveAutomations, maxRepliesPerMonth = l.MaxRepliesPerMonth, features = FeatureNames.Keys(l.Features) },
            usage
        });
    }

    [Authorize(Policy = "OwnerOnly"), HttpPost("checkout")]
    public async Task<IActionResult> Checkout(CheckoutDto dto, [FromServices] InstaSaaS.Application.Settings.SystemSettingsService settings, CancellationToken ct)
    {
        if (!(await settings.GetAsync(ct)).PaymentsEnabled)
            return StatusCode(503, new { error = "پرداخت آنلاین موقتاً غیرفعال است. کمی بعد دوباره تلاش کنید." });
        try
        {
            var r = await _billing.CheckoutAsync(Guid.Parse(User.FindFirst("tid")!.Value), dto.PlanId, dto.Code, ct);
            return Ok(new { paymentUrl = r.PaymentUrl, activated = r.Activated });
        }
        catch (BillingException ex) { return BadRequest(new { error = ex.Message }); }
        catch (Exception ex) when (ex is PaymentGatewayException or HttpRequestException)
        {
            await (HttpContext.RequestServices.GetService<InstaSaaS.Application.Settings.ErrorSink>()?.ReportAsync(ErrorKind.Payment, "checkout: " + ex.Message) ?? Task.CompletedTask);
            return StatusCode(502, new { error = "اتصال به درگاه پرداخت ناموفق بود" });
        }
    }

    // Browser lands here after paying. We use ONLY trackId from the query and verify server-side.
    [AllowAnonymous, HttpGet("callback")]
    public async Task<IActionResult> Callback([FromQuery] string? trackId, CancellationToken ct)
    {
        var front = _opt.FrontendBaseUrl.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(trackId)) return Redirect($"{front}/dashboard/billing?status=failed");
        try
        {
            var (outcome, invId) = await _billing.FinalizeAsync(trackId, ct);
            if (outcome == PayOutcome.NotPaid && invId is not null) await _billing.MarkFailedAsync(invId.Value, ct);
            var status = outcome switch { PayOutcome.Paid => "success", PayOutcome.Mismatch => "review", _ => "failed" };
            return Redirect($"{front}/dashboard/billing?status={status}" + (invId is null ? "" : $"&invoice={invId}"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Gateway unreachable: the reconciliation worker will finish it; don't tell the user it failed.
            await (HttpContext.RequestServices.GetService<InstaSaaS.Application.Settings.ErrorSink>()?.ReportAsync(ErrorKind.Payment, "callback verify: " + ex.Message) ?? Task.CompletedTask);
            return Redirect($"{front}/dashboard/billing?status=pending");
        }
    }

    [Authorize(Policy = "OwnerOnly"), HttpGet("invoices")]
    public async Task<IActionResult> Invoices(CancellationToken ct) =>
        Ok(await _db.Invoices.AsNoTracking().OrderByDescending(i => i.CreatedAt)
            .Select(i => new { i.Id, i.AmountRial, i.OriginalAmountRial, i.DiscountRial, Status = i.Status.ToString(), i.CreatedAt, i.PlanId }).Take(100).ToListAsync(ct));
}
