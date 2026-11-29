// Page-level permissions. Owner/Admin/Viewer behave as before (the endpoint policies already limit what each may do);
// a Delegate gets exactly the PagePerms granted on that page and nothing on pages without a PageAccess row.
using System.Security.Claims;
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Api;

public class AccessGuard
{
    private readonly AppDbContext _db;
    public AccessGuard(AppDbContext db) => _db = db;

    public static bool IsDelegate(ClaimsPrincipal u) => u.IsInRole("Delegate");
    private static Guid Uid(ClaimsPrincipal u) => Guid.Parse(u.FindFirst("sub")!.Value);

    private async Task<string?> PhoneAsync(ClaimsPrincipal u, CancellationToken ct) =>
        await _db.Users.AsNoTracking().Where(x => x.Id == Uid(u)).Select(x => x.Phone).FirstOrDefaultAsync(ct);

    // Permissions on one page (accounts are already tenant-filtered, so a foreign account id simply has no row).
    public async Task<PagePerms> PermsAsync(ClaimsPrincipal u, Guid accountId, CancellationToken ct)
    {
        if (!IsDelegate(u)) return PagePerms.All;
        var phone = await PhoneAsync(u, ct);
        if (phone is null) return PagePerms.None;
        var p = await _db.PageAccesses.AsNoTracking().Where(x => x.AccountId == accountId && x.Phone == phone).Select(x => (PagePerms?)x.Perms).FirstOrDefaultAsync(ct);
        return p ?? PagePerms.None;
    }

    public async Task<bool> HasAnyAsync(ClaimsPrincipal u, Guid accountId, PagePerms any, CancellationToken ct) =>
        ((await PermsAsync(u, accountId, ct)) & any) != 0;

    // For delegates: every page they may touch with its permissions.
    public async Task<Dictionary<Guid, PagePerms>> MineAsync(ClaimsPrincipal u, CancellationToken ct)
    {
        var phone = await PhoneAsync(u, ct);
        if (phone is null) return new();
        return await _db.PageAccesses.AsNoTracking().Where(x => x.Phone == phone).ToDictionaryAsync(x => x.AccountId, x => x.Perms, ct);
    }

    public static PagePerms ForTrigger(TriggerType t) => t == TriggerType.Dm ? PagePerms.DmAutomations : PagePerms.CommentAutomations;
}
