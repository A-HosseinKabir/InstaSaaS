using System.Reflection;
using InstaSaaS.Api;
using InstaSaaS.Application.Auth;
using InstaSaaS.Domain;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace InstaSaaS.Tests;

// Backend-enforced split between SuperAdmin and Support (not just hidden buttons).
public class AdminRoleTests
{
    // The only admin endpoints Support may call: read users/pages/subscriptions + tickets + "who am I".
    private static readonly HashSet<string> SupportAllowed = new()
    {
        "Me", "Users", "User_", "Subscriptions", "Pages", "Page", "PageDetail", "Tickets", "Ticket", "TicketReply", "TicketStatus", "TicketDetail", "TicketStatusSet"
    };

    private static IEnumerable<MethodInfo> AdminActions() =>
        new[] { typeof(AdminController), typeof(AdminOpsController) }
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes().Any(a => a is HttpMethodAttribute));

    [Fact]
    public void Every_admin_endpoint_is_guarded()
    {
        foreach (var m in AdminActions().Where(m => m.Name != "Me"))
            Assert.True(m.GetCustomAttributes().Any(a => a is SuperAdminAttribute or AdminStaffAttribute),
                $"{m.DeclaringType!.Name}.{m.Name} has no admin guard");
    }

    [Fact]
    public void Support_guard_is_only_on_the_allowed_read_and_ticket_endpoints()
    {
        foreach (var m in AdminActions().Where(m => m.GetCustomAttributes().Any(a => a is AdminStaffAttribute)))
            Assert.True(SupportAllowed.Contains(m.Name), $"{m.Name} is open to Support but is not on the allow-list");
    }

    [Fact]
    public void Money_plans_settings_admins_and_emergency_stop_are_super_admin_only()
    {
        string[] sensitive = { "Payments", "PaymentDetail", "Grant", "Extend", "Revoke", "Block", "PutSettings", "GetSettings", "EmergencyStop", "Admins", "Queue" };
        foreach (var name in sensitive)
        {
            var ms = AdminActions().Where(m => m.Name.StartsWith(name)).ToList();
            Assert.NotEmpty(ms);
            foreach (var m in ms) Assert.Contains(m.GetCustomAttributes(), a => a is SuperAdminAttribute);
        }
    }
}
