// Keeps every received comment so the dashboard can list the ones nobody answered yet.
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Engine;

public class CommentService
{
    private readonly AppDbContext _db;
    public CommentService(AppDbContext db) => _db = db;

    // Background code: no tenant in context, so scope by account explicitly.
    public async Task RecordAsync(IncomingEvent e, CancellationToken ct)
    {
        if (e.Type != TriggerType.Comment || string.IsNullOrWhiteSpace(e.CommentId)) return;
        var acc = await _db.InstagramAccounts.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(a => a.BoxAccountId == e.BoxAccountId, ct);
        if (acc is null) return;
        if (e.SenderIgId == acc.InstagramUserId) return;                       // our own replies come back as comments too
        if (await _db.Comments.IgnoreQueryFilters().AnyAsync(c => c.AccountId == acc.Id && c.CommentId == e.CommentId, ct)) return;   // webhook retry

        _db.Comments.Add(new CommentRecord
        {
            AccountId = acc.Id, MediaId = e.MediaId ?? "", CommentId = e.CommentId, FromId = e.SenderIgId,
            Username = e.SenderUsername ?? "", Text = Trim(e.Text, 2200),
        });
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { /* parallel duplicate: the unique index already protects us */ }
    }

    // Called after any reply (public or private) to that comment was sent.
    public async Task MarkAnsweredAsync(Guid accountId, string? commentId, string by, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(commentId)) return;
        var c = await _db.Comments.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.AccountId == accountId && x.CommentId == commentId, ct);
        if (c is null || c.AnsweredAt is not null) return;
        c.AnsweredAt = DateTime.UtcNow; c.AnsweredBy = by;
        await _db.SaveChangesAsync(ct);
    }

    private static string Trim(string? s, int max) { s ??= ""; return s.Length <= max ? s : s[..max]; }
}
