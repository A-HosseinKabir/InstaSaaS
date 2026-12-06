using InstaSaaS.Application.Auth;
using InstaSaaS.Application.Billing;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure.Payment;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InstaSaaS.Tests;

public class PlanAdminTests
{
    private static Guid AddPlan(TestDb db, Action<Plan> cfg)
    {
        using var c = db.New();
        var p = new Plan { Name = "P", PriceRial = 10_000_000, DurationDays = 30, MaxInstagramAccounts = 2, MaxAutomations = 5 };
        cfg(p); c.Plans.Add(p); c.SaveChanges();
        return p.Id;
    }

    [Fact]
    public void Plan_discount_applies_only_before_its_end_date()
    {
        var p = new Plan { PriceRial = 10_000_000, DiscountPercent = 20 };
        Assert.Equal(8_000_000, BillingService.EffectivePrice(p, DateTime.UtcNow));
        p.DiscountEndsAt = DateTime.UtcNow.AddDays(1);
        Assert.Equal(8_000_000, BillingService.EffectivePrice(p, DateTime.UtcNow));
        p.DiscountEndsAt = DateTime.UtcNow.AddDays(-1);
        Assert.Equal(10_000_000, BillingService.EffectivePrice(p, DateTime.UtcNow));
    }

    [Fact]
    public async Task Checkout_stacks_plan_discount_and_coupon_and_invoice_stores_final_amount()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        var plan = AddPlan(db, p => p.DiscountPercent = 20);               // 8,000,000 after plan discount
        using (var c = db.New()) { c.DiscountCodes.Add(new DiscountCode { Code = "OFF10", Percent = 10 }); c.SaveChanges(); }
        using var ctx = db.New();
        await Make.Billing(ctx, new FakePay { NextTrack = 5 }).CheckoutAsync(w.TenantId, plan, " off10 ", default);
        using var chk = db.New();
        var inv = chk.Invoices.IgnoreQueryFilters().Single();
        Assert.Equal(7_200_000, inv.AmountRial);
        Assert.Equal(10_000_000, inv.OriginalAmountRial);
        Assert.Equal(2_800_000, inv.DiscountRial);
        Assert.NotNull(inv.DiscountCodeId);
    }

    [Fact]
    public async Task Invalid_expired_or_wrong_plan_coupon_is_refused()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        var plan = AddPlan(db, _ => { });
        using (var c = db.New())
        {
            c.DiscountCodes.AddRange(new DiscountCode { Code = "OLD", Percent = 10, ExpiresAt = DateTime.UtcNow.AddDays(-1) },
                new DiscountCode { Code = "USED", Percent = 10, MaxUses = 1, UsedCount = 1 },
                new DiscountCode { Code = "OTHER", Percent = 10, PlanId = Guid.NewGuid() },
                new DiscountCode { Code = "OFF", Percent = 10, IsActive = false });
            c.SaveChanges();
        }
        foreach (var code in new[] { "OLD", "USED", "OTHER", "OFF", "NOPE" })
        {
            using var ctx = db.New();
            await Assert.ThrowsAsync<BillingException>(() => Make.Billing(ctx, new FakePay()).CheckoutAsync(w.TenantId, plan, code, default));
        }
    }

    [Fact]
    public async Task Fully_discounted_checkout_activates_without_gateway_and_counts_the_coupon()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db, status: SubscriptionStatus.Trial);
        var plan = AddPlan(db, _ => { });
        using (var c = db.New()) { c.DiscountCodes.Add(new DiscountCode { Code = "FREE", Percent = 100 }); c.SaveChanges(); }
        using var ctx = db.New();
        var r = await Make.Billing(ctx, new FakePay()).CheckoutAsync(w.TenantId, plan, "FREE", default);
        Assert.True(r.Activated); Assert.Null(r.PaymentUrl);
        using var chk = db.New();
        var t = chk.Tenants.Single(x => x.Id == w.TenantId);
        Assert.Equal(plan, t.PlanId); Assert.Equal(SubscriptionStatus.Active, t.SubscriptionStatus);
        Assert.Equal(1, chk.DiscountCodes.Single().UsedCount);
        Assert.Equal(InvoiceStatus.Paid, chk.Invoices.IgnoreQueryFilters().Single().Status);
    }

    [Fact]
    public async Task Limits_follow_plan_trial_plan_and_default()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        using (var c = db.New()) Assert.Equal(PlanLimitsService.TrialDefault.MaxActiveAutomations, (await new PlanLimitsService(c).ForTenantAsync(w.TenantId, default)).MaxActiveAutomations);
        AddPlan(db, p => { p.IsTrialPlan = true; p.MaxAutomations = 9; p.Features = PlanFeatures.Inbox; });
        using (var c = db.New())
        {
            var l = await new PlanLimitsService(c).ForTenantAsync(w.TenantId, default);
            Assert.Equal(9, l.MaxActiveAutomations); Assert.Equal(PlanFeatures.Inbox, l.Features);
        }
        var paid = AddPlan(db, p => { p.MaxAutomations = 50; p.MaxRepliesPerMonth = 10; });
        using (var c = db.New()) { c.Tenants.Single(t => t.Id == w.TenantId).PlanId = paid; c.SaveChanges(); }
        using (var c = db.New()) Assert.Equal(50, (await new PlanLimitsService(c).ForTenantAsync(w.TenantId, default)).MaxActiveAutomations);
    }

    [Fact]
    public async Task Reply_counter_increments_per_month()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        for (var i = 0; i < 3; i++) { using var c = db.New(); await PlanLimitsService.AddReplyAsync(c, w.TenantId, default); }
        using var chk = db.New();
        Assert.Equal(3, await new PlanLimitsService(chk).RepliesThisMonthAsync(w.TenantId, default));
    }

    [Fact]
    public async Task Automation_is_skipped_when_the_monthly_reply_cap_is_reached()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        var plan = AddPlan(db, p => p.MaxRepliesPerMonth = 1);
        using (var c = db.New()) { c.Tenants.Single(t => t.Id == w.TenantId).PlanId = plan; c.SaveChanges(); }
        Seed.AddAutomation(db, w, "price", responses: new[] { ("1000", false) });
        var ig = new FakeIg();
        var (proc, _) = Make.Engine(db, ig, out _);
        await proc.ProcessAsync(Seed.Dm(w, "price", "cust1", "e1"), default);
        await proc.ProcessAsync(Seed.Dm(w, "price", "cust2", "e2"), default);
        Assert.Single(ig.Calls);                                            // 2nd one is over the cap of 1
    }

    [Fact]
    public async Task Blocked_user_cannot_log_in()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        using (var c = db.New()) { c.Users.Single(u => u.Id == w.UserId).IsBlocked = true; c.SaveChanges(); }
        var sms = new FakeSms();
        using var ctx = db.New();
        var auth = Make.Auth(ctx, sms);
        await auth.RequestOtpAsync("09120000001", default);
        var ex = await Assert.ThrowsAsync<AuthException>(() => auth.VerifyOtpAsync("09120000001", sms.Otps.Last().Code, default));
        Assert.Equal(403, ex.Status);
    }

    [Fact]
    public async Task Team_member_limit_comes_from_the_plan()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        var plan = AddPlan(db, p => p.MaxTeamMembers = 3);
        using (var c = db.New()) { c.Tenants.Single(t => t.Id == w.TenantId).PlanId = plan; c.SaveChanges(); }
        using var ctx = db.New();
        Assert.Equal(3, (await new PlanLimitsService(ctx).ForTenantAsync(w.TenantId, default)).MaxTeamMembers);
    }

    [Fact]
    public async Task Error_sink_stores_errors_with_kind_and_account()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        using (var c = db.New())
        {
            InstaSaaS.Application.Settings.ErrorSink.Add(c, ErrorKind.Send, "boom", accountId: w.AccountId);
            await c.SaveChangesAsync();
        }
        using var chk = db.New();
        var e = chk.SystemErrors.Single();
        Assert.Equal(ErrorKind.Send, e.Kind); Assert.Equal(ErrorState.New, e.State); Assert.Equal(w.AccountId, e.AccountId);
    }
}
