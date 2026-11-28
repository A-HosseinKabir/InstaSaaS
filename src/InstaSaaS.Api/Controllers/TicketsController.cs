// Support tickets: any member of a tenant can open a ticket and follow it. Scoped manually by tenant (no global filter).
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Api;

public record NewTicketDto(string Subject, string Message);
public record TicketReplyDto(string Message);

[ApiController, Route("api/tickets"), Authorize(Policy = "AnyMember")]
public class TicketsController : ControllerBase
{
    private const int MaxSubject = 150, MaxBody = 4000, MaxOpenPerTenant = 20;
    private readonly AppDbContext _db;
    public TicketsController(AppDbContext db) => _db = db;
    private Guid Tid => Guid.Parse(User.FindFirst("tid")!.Value);
    private Guid Uid => Guid.Parse(User.FindFirst("sub")!.Value);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) =>
        Ok(await _db.Tickets.AsNoTracking().Where(t => t.TenantId == Tid)
            .OrderByDescending(t => t.UpdatedAt).Take(100)
            .Select(t => new { t.Id, t.Subject, status = t.Status.ToString(), t.CreatedAt, t.UpdatedAt }).ToListAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var t = await _db.Tickets.AsNoTracking().Include(x => x.Messages).FirstOrDefaultAsync(x => x.Id == id && x.TenantId == Tid, ct);
        if (t is null) return NotFound();
        return Ok(new
        {
            t.Id, t.Subject, status = t.Status.ToString(), t.CreatedAt,
            messages = t.Messages.OrderBy(m => m.CreatedAt).Select(m => new { m.Id, m.FromStaff, m.Body, m.CreatedAt })
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(NewTicketDto dto, CancellationToken ct)
    {
        var subject = (dto.Subject ?? "").Trim(); var body = (dto.Message ?? "").Trim();
        if (subject.Length == 0 || subject.Length > MaxSubject) return BadRequest(new { error = $"عنوان باید بین ۱ تا {MaxSubject} حرف باشد" });
        if (body.Length == 0 || body.Length > MaxBody) return BadRequest(new { error = $"متن پیام باید بین ۱ تا {MaxBody} حرف باشد" });
        if (await _db.Tickets.CountAsync(t => t.TenantId == Tid && t.Status != TicketStatus.Closed, ct) >= MaxOpenPerTenant)
            return StatusCode(429, new { error = "تعداد تیکت‌های باز شما زیاد است. اول تیکت‌های قبلی را ببندید." });
        var t = new Ticket { TenantId = Tid, UserId = Uid, Subject = subject };
        t.Messages.Add(new TicketMessage { Body = body });
        _db.Tickets.Add(t);
        await _db.SaveChangesAsync(ct);
        return Ok(new { t.Id });
    }

    [HttpPost("{id:guid}/messages")]
    public async Task<IActionResult> Reply(Guid id, TicketReplyDto dto, CancellationToken ct)
    {
        var body = (dto.Message ?? "").Trim();
        if (body.Length == 0 || body.Length > MaxBody) return BadRequest(new { error = $"متن پیام باید بین ۱ تا {MaxBody} حرف باشد" });
        var t = await _db.Tickets.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == Tid, ct);
        if (t is null) return NotFound();
        if (t.Status == TicketStatus.Closed) return Conflict(new { error = "این تیکت بسته شده است" });
        _db.TicketMessages.Add(new TicketMessage { TicketId = t.Id, Body = body });
        t.Status = TicketStatus.Open; t.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/close")]
    public async Task<IActionResult> Close(Guid id, CancellationToken ct)
    {
        var t = await _db.Tickets.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == Tid, ct);
        if (t is null) return NotFound();
        t.Status = TicketStatus.Closed; t.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }
}
