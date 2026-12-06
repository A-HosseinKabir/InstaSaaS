using InstaSaaS.Domain;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Infrastructure;

// Inserts starter plans ONLY if the table is empty (never overwrites your own plans). Prices are in RIALS.
// Afterwards the super admin panel (/admin/plans) is the place to edit them.
public static class PlanSeeder
{
    public static async Task SeedAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (await db.Plans.AnyAsync(ct)) return;
        db.Plans.AddRange(
            new Plan { Name = "دورهٔ آزمایشی", Description = "محدودیت‌های کاربران تازه‌وارد در دورهٔ آزمایشی", PriceRial = 0, DurationDays = 7, MaxInstagramAccounts = 1, MaxAutomations = 3, MaxRepliesPerMonth = 200, IsTrialPlan = true, IsPublic = false, SortOrder = 0 },
            new Plan { Name = "پایه",    PriceRial = 1_500_000, DurationDays = 30, MaxInstagramAccounts = 1, MaxAutomations = 5, MaxRepliesPerMonth = 2_000, Features = PlanFeatures.Inbox | PlanFeatures.UnansweredComments, SortOrder = 1 },
            new Plan { Name = "حرفه‌ای", PriceRial = 3_500_000, DurationDays = 30, MaxInstagramAccounts = 3, MaxAutomations = 25, MaxRepliesPerMonth = 15_000, Features = PlanFeatures.All & ~PlanFeatures.Showcase, SortOrder = 2 },
            new Plan { Name = "سازمانی", PriceRial = 7_500_000, DurationDays = 30, MaxInstagramAccounts = 10, MaxAutomations = 100, MaxRepliesPerMonth = null, Features = PlanFeatures.All, SortOrder = 3 });
        await db.SaveChangesAsync(ct);
    }
}
