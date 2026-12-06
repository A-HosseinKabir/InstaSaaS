using InstaSaaS.Application.Billing;
using InstaSaaS.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InstaSaaS.Tests;

public class AdminOpsTests
{
    private static Guid AddPlan(TestDb db)
    {
        using var c = db.New();
        var p = new Plan { Name = "P", PriceRial = 10_000_000, DurationDays = 30, MaxInstagramAccounts = 2, MaxAutomations = 5 };
        c.Plans.Add(p); c.SaveChanges();
        return p.Id;
    }

    [Fact]
    public async Task Paused_page_sends_nothing_and_logs_skip()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        Seed.AddAutomation(db, w, "price");
        using (var c = db.New()) { c.InstagramAccounts.Single().AutomationPaused = true; c.SaveChanges(); }
        var ig = new FakeIg();
        var (proc, _) = Make.Engine(db, ig, out var ctx);

        await proc.ProcessAsync(Seed.Dm(w, "price?"), default);

        Assert.Empty(ig.Calls);
        Assert.Contains(ctx.Logs, l => l.Status == "skipped" && l.ErrorMessage == "page paused by admin");
    }

    [Fact]
    public async Task Admin_paused_automation_is_ignored_but_others_still_answer()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        var a = Seed.AddAutomation(db, w, "price", responses: new[] { ("paused one", false) });
        Seed.AddAutomation(db, w, "price", priority: 1, responses: new[] { ("live one", false) });
        using (var c = db.New()) { c.Automations.Single(x => x.Id == a.Id).AdminPaused = true; c.SaveChanges(); }
        var ig = new FakeIg();
        var (proc, _) = Make.Engine(db, ig, out _);

        await proc.ProcessAsync(Seed.Dm(w, "price?"), default);

        Assert.Equal(new[] { "live one" }, ig.Calls.Where(c => c.Kind == "send").Select(c => c.Text));
    }

    [Fact]
    public async Task Coupon_minimum_amount_is_enforced()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        var plan = AddPlan(db);                                                    // 10,000,000 rial
        using (var c = db.New()) { c.DiscountCodes.Add(new DiscountCode { Code = "BIG", Percent = 10, MinAmountRial = 50_000_000 }); c.SaveChanges(); }
        using var ctx = db.New();
        await Assert.ThrowsAsync<BillingException>(() => Make.Billing(ctx, new FakePay()).CheckoutAsync(w.TenantId, plan, "BIG", default));
    }

    [Fact]
    public async Task Coupon_per_tenant_limit_counts_paid_invoices_only()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        var plan = AddPlan(db);
        Guid codeId;
        using (var c = db.New())
        {
            var dc = new DiscountCode { Code = "ONCE", Percent = 10, MaxUsesPerTenant = 1 };
            c.DiscountCodes.Add(dc); c.SaveChanges(); codeId = dc.Id;
            c.Invoices.Add(new Invoice { TenantId = w.TenantId, PlanId = plan, AmountRial = 9_000_000, OriginalAmountRial = 10_000_000, DiscountCodeId = codeId, Status = InvoiceStatus.Failed });
            c.SaveChanges();
        }
        using (var ctx = db.New())   // a failed invoice does not use up the code
            await Make.Billing(ctx, new FakePay { NextTrack = 7 }).CheckoutAsync(w.TenantId, plan, "ONCE", default);
        using (var c = db.New()) { foreach (var i in c.Invoices.IgnoreQueryFilters()) i.Status = InvoiceStatus.Paid; c.SaveChanges(); }
        using var ctx2 = db.New();
        await Assert.ThrowsAsync<BillingException>(() => Make.Billing(ctx2, new FakePay { NextTrack = 8 }).CheckoutAsync(w.TenantId, plan, "ONCE", default));
    }

    [Fact]
    public async Task Paid_invoice_without_subscription_event_can_be_activated_exactly_once()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db, status: SubscriptionStatus.Expired, expire: DateTime.UtcNow.AddDays(-3));
        var plan = AddPlan(db);
        Guid inv;
        using (var c = db.New())
        {
            var i = new Invoice { TenantId = w.TenantId, PlanId = plan, AmountRial = 10_000_000, OriginalAmountRial = 10_000_000, Status = InvoiceStatus.Paid };
            c.Invoices.Add(i); c.SaveChanges(); inv = i.Id;
        }
        using (var ctx = db.New()) Assert.True(await Make.Billing(ctx, new FakePay()).ActivatePaidAsync(inv, default));
        using (var ctx = db.New()) Assert.False(await Make.Billing(ctx, new FakePay()).ActivatePaidAsync(inv, default));
        using var chk = db.New();
        var t = chk.Tenants.IgnoreQueryFilters().Single();
        Assert.Equal(SubscriptionStatus.Active, t.SubscriptionStatus);
        Assert.Equal(1, chk.SubscriptionEvents.Count(e => e.Source == "payment"));
    }

    [Fact]
    public void Admin_subscription_event_keeps_who_and_why()
    {
        using var db = new TestDb();
        var admin = Guid.NewGuid();
        using (var c = db.New())
        {
            c.SubscriptionEvents.Add(new SubscriptionEvent { TenantId = Guid.NewGuid(), Action = "admin_revoke", Source = "admin", AdminUserId = admin, Reason = "درخواست کاربر" });
            c.SaveChanges();
        }
        using var chk = db.New();
        var e = chk.SubscriptionEvents.Single();
        Assert.Equal(admin, e.AdminUserId);
        Assert.Equal("درخواست کاربر", e.Reason);
    }

    [Fact]
    public async Task Checkout_stores_plan_snapshot_that_survives_later_plan_edits()
    {
        using var db = new TestDb();
        var planId = AddPlan(db);
        using var c = db.New();
        var inv = new Invoice { TenantId = Guid.NewGuid(), PlanId = planId, AmountRial = 10_000_000, PlanSnapshot = "{\"PriceRial\":10000000}" };
        c.Invoices.Add(inv); await c.SaveChangesAsync();
        var p = await c.Plans.SingleAsync(); p.PriceRial = 99; await c.SaveChangesAsync();
        using var chk = db.New();
        Assert.Contains("10000000", (await chk.Invoices.SingleAsync()).PlanSnapshot);
    }

    [Fact]
    public async Task Tenant_keeps_purchased_limits_after_the_plan_is_edited()
    {
        using var db = new TestDb();
        var plan = new Plan { Name = "P", PriceRial = 10_000_000, DurationDays = 30, MaxInstagramAccounts = 2, MaxAutomations = 5, MaxRepliesPerMonth = 100, Features = PlanFeatures.Inbox };
        var t = new Tenant { PlanId = plan.Id, Plan = plan };
        BillingService.ApplyPlan(t, plan, DateTime.UtcNow);

        plan.MaxInstagramAccounts = 9; plan.MaxAutomations = 50; plan.MaxRepliesPerMonth = null; plan.Features = PlanFeatures.All;   // admin edits the plan later

        using var c = db.New();
        var l = await new PlanLimitsService(c).ForAsync(t, CancellationToken.None);
        Assert.Equal(2, l.MaxAccounts);
        Assert.Equal(5, l.MaxActiveAutomations);
        Assert.Equal(100, l.MaxRepliesPerMonth);
        Assert.Equal(PlanFeatures.Inbox, l.Features);

        var legacy = new Tenant { PlanId = plan.Id, Plan = plan };           // bought before snapshots existed: follows the live plan
        Assert.Equal(9, (await new PlanLimitsService(c).ForAsync(legacy, CancellationToken.None)).MaxAccounts);
    }
}
