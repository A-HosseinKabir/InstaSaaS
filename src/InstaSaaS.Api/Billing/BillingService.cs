// Billing: checkout, server-side verify, subscription activation.
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using InstaSaaS.Infrastructure.Payment;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InstaSaaS.Application.Billing;

public class BillingOptions
{
    public string PublicApiBaseUrl { get; set; } = "";   // e.g. https://api.yourdomain.com (must be reachable by the user's browser)
    public string FrontendBaseUrl { get; set; } = "";    // e.g. https://app.yourdomain.com
    public int TrialDays { get; set; } = 7;
}

public class BillingException : Exception { public BillingException(string m) : base(m) { } }
public enum PayOutcome { Unknown, Paid, NotPaid, Mismatch }

public class BillingService
{
    private const string GatewayName = "zibal";
    private readonly AppDbContext _db;
    private readonly IPaymentGateway _gw;
    private readonly BillingOptions _opt;
    private readonly ILogger<BillingService> _log;
    private readonly InstaSaaS.Application.Settings.ErrorSink? _errors;

    public BillingService(AppDbContext db, IPaymentGateway gw, IOptions<BillingOptions> opt, ILogger<BillingService> log, InstaSaaS.Application.Settings.ErrorSink? errors = null)
    { _db = db; _gw = gw; _opt = opt.Value; _log = log; _errors = errors; }

    // ---- pricing (always computed on the server) ----
    public record Quote(long Original, long PlanDiscount, long CouponDiscount, long Final, Guid? CouponId, string? CouponError)
    {
        public long TotalDiscount => PlanDiscount + CouponDiscount;
    }

    public static long EffectivePrice(Plan p, DateTime now) =>
        p.DiscountPercent > 0 && (p.DiscountEndsAt is null || p.DiscountEndsAt > now)
            ? p.PriceRial - p.PriceRial * Math.Clamp(p.DiscountPercent, 0, 100) / 100
            : p.PriceRial;

    public async Task<Quote> QuoteAsync(Plan plan, string? code, CancellationToken ct, Guid? tenantId = null)
    {
        var now = DateTime.UtcNow;
        var afterPlan = EffectivePrice(plan, now);
        long coupon = 0; Guid? couponId = null; string? err = null;
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (c.Length > 0)
        {
            var dc = await _db.DiscountCodes.AsNoTracking().FirstOrDefaultAsync(x => x.Code == c, ct);
            if (dc is null || !dc.IsActive) err = "کد تخفیف نامعتبر است";
            else if (dc.ExpiresAt is not null && dc.ExpiresAt < now) err = "مهلت این کد تخفیف تمام شده است";
            else if (dc.MaxUses is not null && dc.UsedCount >= dc.MaxUses) err = "ظرفیت استفاده از این کد تخفیف تمام شده است";
            else if (dc.PlanId is not null && dc.PlanId != plan.Id) err = "این کد برای این پلن قابل استفاده نیست";
            else if (dc.MinAmountRial > 0 && afterPlan < dc.MinAmountRial) err = $"این کد برای خریدهای بالای {dc.MinAmountRial / 10:N0} تومان است";
            else if (dc.MaxUsesPerTenant is int per && tenantId is Guid tid
                && await _db.Invoices.IgnoreQueryFilters().CountAsync(i => i.DiscountCodeId == dc.Id && i.TenantId == tid && i.Status == InvoiceStatus.Paid, ct) >= per)
                err = "شما قبلاً از این کد تخفیف استفاده کرده‌اید";
            else
            {
                coupon = dc.Percent > 0 ? afterPlan * Math.Clamp(dc.Percent, 0, 100) / 100 : dc.AmountRial;
                coupon = Math.Clamp(coupon, 0, afterPlan);
                couponId = dc.Id;
            }
        }
        return new Quote(plan.PriceRial, plan.PriceRial - afterPlan, coupon, afterPlan - coupon, couponId, err);
    }

    public async Task<(Plan Plan, Quote Quote)> QuoteAsync(Guid planId, string? code, CancellationToken ct, Guid? tenantId = null)
    {
        var plan = await _db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId && p.IsActive, ct)
                   ?? throw new BillingException("پلن نامعتبر است");
        return (plan, await QuoteAsync(plan, code, ct, tenantId));
    }

    public record CheckoutResult(string? PaymentUrl, bool Activated);

    // Price ALWAYS comes from the Plan row (and coupon table), never from the client.
    public async Task<string> StartCheckoutAsync(Guid tenantId, Guid planId, CancellationToken ct) =>
        (await CheckoutAsync(tenantId, planId, null, ct)).PaymentUrl ?? throw new BillingException("این پلن رایگان است");

    public async Task<CheckoutResult> CheckoutAsync(Guid tenantId, Guid planId, string? code, CancellationToken ct)
    {
        var (plan, q) = await QuoteAsync(planId, code, ct, tenantId);
        if (q.CouponError is not null) throw new BillingException(q.CouponError);
        if (q.Final < 0 || (q.Final > 0 && q.Final < 1000)) throw new BillingException("مبلغ پلن کمتر از حداقل درگاه است");

        var inv = new Invoice
        {
            TenantId = tenantId, PlanId = plan.Id, AmountRial = q.Final,
            OriginalAmountRial = q.Original, DiscountRial = q.TotalDiscount, DiscountCodeId = q.CouponId,
            PlanSnapshot = PlanTerms.Json(plan)
        };

        if (q.Final == 0)
        {   // free after discount: no gateway, activate right away
            inv.Status = InvoiceStatus.Paid;
            await using var t = await _db.Database.BeginTransactionAsync(ct);
            _db.Invoices.Add(inv);
            await ActivateAsync(inv, plan, ct);
            await _db.SaveChangesAsync(ct);
            await t.CommitAsync(ct);
            return new CheckoutResult(null, true);
        }

        _db.Invoices.Add(inv);
        await _db.SaveChangesAsync(ct);

        try
        {
            var start = await _gw.StartAsync(inv.AmountRial, inv.Id.ToString(),
                $"{_opt.PublicApiBaseUrl.TrimEnd('/')}/api/billing/callback", $"اشتراک {plan.Name}", ct);
            _db.Transactions.Add(new PaymentTransaction { InvoiceId = inv.Id, Gateway = GatewayName, Authority = start.TrackId.ToString() });
            await _db.SaveChangesAsync(ct);
            return new CheckoutResult(start.PaymentUrl, false);
        }
        catch
        {
            inv.Status = InvoiceStatus.Failed;
            await _db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    // Starts/extends the subscription and counts the coupon. Caller saves and owns the DB transaction.
    // Also used by the super admin to grant a plan by hand (no invoice) - see AdminActivate.
    private async Task ActivateAsync(Invoice inv, Plan plan, CancellationToken ct)
    {
        var tenant = await _db.Tenants.IgnoreQueryFilters().FirstAsync(t => t.Id == inv.TenantId, ct);
        var now = DateTime.UtcNow;
        var started = tenant.PlanId == plan.Id && tenant.SubscriptionStatus == SubscriptionStatus.Active && tenant.ExpireDate > now ? tenant.ExpireDate!.Value : now;
        ApplyPlan(tenant, plan, now);
        _db.SubscriptionEvents.Add(new SubscriptionEvent
        {
            TenantId = tenant.Id, PlanId = plan.Id, PlanName = plan.Name, Action = "purchase", Days = plan.DurationDays,
            ExpireAfter = tenant.ExpireDate, StartedAt = started, Source = "payment", Note = $"فاکتور {inv.Id}"
        });
        if (inv.DiscountCodeId is Guid cid)
            await _db.DiscountCodes.Where(d => d.Id == cid).ExecuteUpdateAsync(x => x.SetProperty(d => d.UsedCount, d => d.UsedCount + 1), ct);
    }

    // Admin repair: a Paid invoice whose subscription was never started (no "payment" history entry). Safe to call twice.
    public async Task<bool> ActivatePaidAsync(Guid invoiceId, CancellationToken ct)
    {
        var inv = await _db.Invoices.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == invoiceId && i.Status == InvoiceStatus.Paid, ct);
        if (inv is null) return false;
        if (await _db.SubscriptionEvents.AnyAsync(e => e.TenantId == inv.TenantId && e.Source == "payment" && e.CreatedAt >= inv.CreatedAt, ct)) return false;
        var plan = await _db.Plans.FirstAsync(p => p.Id == inv.PlanId, ct);
        await using var dbTx = await _db.Database.BeginTransactionAsync(ct);
        await ActivateAsync(inv, plan, ct);
        await _db.SaveChangesAsync(ct);
        await dbTx.CommitAsync(ct);
        return true;
    }

    // Renewing the same plan while active stacks time; new plan / expired starts from now (no proration).
    public static void ApplyPlan(Tenant tenant, Plan plan, DateTime now, int? days = null)
    {
        var renewing = tenant.PlanId == plan.Id && tenant.SubscriptionStatus == SubscriptionStatus.Active && tenant.ExpireDate > now;
        var from = renewing ? tenant.ExpireDate!.Value : now;
        tenant.PlanId = plan.Id;
        tenant.PlanSnapshot = PlanTerms.Json(plan);          // freeze today's terms for this customer
        tenant.SubscriptionStatus = SubscriptionStatus.Active;
        tenant.ExpireDate = from.AddDays(days ?? plan.DurationDays);
    }

    // Idempotent: safe to call from the browser callback AND from the reconciliation worker, even concurrently.
    public async Task<(PayOutcome Outcome, Guid? InvoiceId)> FinalizeAsync(string trackId, CancellationToken ct)
    {
        if (!long.TryParse(trackId, out var track)) return (PayOutcome.Unknown, null);

        var tx = await _db.Transactions.FirstOrDefaultAsync(t => t.Authority == trackId && t.Gateway == GatewayName, ct);
        if (tx is null) return (PayOutcome.Unknown, null);
        var inv = await _db.Invoices.IgnoreQueryFilters().FirstAsync(i => i.Id == tx.InvoiceId, ct);
        if (inv.Status == InvoiceStatus.Paid) return (PayOutcome.Paid, inv.Id);

        var v = await _gw.VerifyAsync(track, ct);          // network errors propagate: caller shows "pending", worker retries later
        tx.Response = System.Text.Json.JsonSerializer.Serialize(v);        // kept for the admin's transaction details
        await _db.SaveChangesAsync(ct);
        if (!v.Paid) return (PayOutcome.NotPaid, inv.Id);

        // Never trust the redirect: compare gateway-reported amount and orderId with OUR invoice.
        if (v.AmountRial != inv.AmountRial || v.OrderId != inv.Id.ToString())
        {
            _log.LogError("Payment mismatch! invoice {Inv} expected {Exp} got {Amt}/{Order}", inv.Id, inv.AmountRial, v.AmountRial, v.OrderId);
            if (_errors is not null) await _errors.ReportAsync(ErrorKind.Payment, $"مغایرت مبلغ/سفارش در فاکتور {inv.Id}: انتظار {inv.AmountRial}، درگاه {v.AmountRial}");
            return (PayOutcome.Mismatch, inv.Id);          // money may have moved: needs manual review, subscription NOT activated
        }

        await using var dbTx = await _db.Database.BeginTransactionAsync(ct);
        // Atomic claim: only one caller flips the invoice to Paid and extends the subscription.
        var claimed = await _db.Invoices.IgnoreQueryFilters()
            .Where(i => i.Id == inv.Id && i.Status != InvoiceStatus.Paid)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvoiceStatus.Paid), ct);
        if (claimed == 0) { await dbTx.RollbackAsync(ct); return (PayOutcome.Paid, inv.Id); }

        tx.Success = true;
        tx.RefId = v.RefNumber;

        var plan = await _db.Plans.FirstAsync(p => p.Id == inv.PlanId, ct);
        await ActivateAsync(inv, plan, ct);

        await _db.SaveChangesAsync(ct);
        await dbTx.CommitAsync(ct);
        return (PayOutcome.Paid, inv.Id);
    }

    public Task MarkFailedAsync(Guid invoiceId, CancellationToken ct) =>
        _db.Invoices.IgnoreQueryFilters().Where(i => i.Id == invoiceId && i.Status == InvoiceStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvoiceStatus.Failed), ct);
}
