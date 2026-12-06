// Automations CRUD (with responses), validation, plan limits, logs API
using System.Text.Json;
using InstaSaaS.Domain;
using InstaSaaS.Engine;
using InstaSaaS.Infrastructure;
using InstaSaaS.Infrastructure.BoxApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Api;

public record ResponseDto(MessageType MessageType, string Content, bool RequireFollow);

// The trailing parameters have defaults so older clients/tests that omit them keep working.
public record AutomationDto(
    Guid AccountId, TriggerType TriggerType, string Keywords, MatchType MatchType,
    int Priority, int? FollowUpAfterHours, string? FollowUpText, bool IsActive, List<ResponseDto> Responses,
    DmScope DmScope = DmScope.AllMessages, CommentScope CommentScope = CommentScope.AllPosts, List<string>? PostIds = null,
    bool MatchAll = false, ReplyChannel ReplyChannel = ReplyChannel.Dm, string? PublicReplyText = null,
    bool RequireFollow = false, string? FollowNoticeText = null, string? FollowButtonText = null,
    List<string>? PublicReplyVariants = null);          // extra public reply texts (random pick); at most MaxVariants

public record AutomationView(
    Guid Id, Guid AccountId, TriggerType TriggerType, string Keywords, MatchType MatchType,
    int Priority, int? FollowUpAfterHours, string? FollowUpText, bool IsActive, List<ResponseDto> Responses,
    DmScope DmScope, CommentScope CommentScope, List<string> PostIds, bool MatchAll, ReplyChannel ReplyChannel,
    string? PublicReplyText, bool RequireFollow, string? FollowNoticeText, string? FollowButtonText,
    List<string> PublicReplyVariants);

public record SetActiveDto(bool IsActive);

// One keyword that is already used by another active automation of the same page/trigger/scope.
// Full settings of the old automation, so the user can see exactly what they would be replacing.
public record ConflictSettings(DmScope DmScope, CommentScope CommentScope, int PostCount, ReplyChannel ReplyChannel,
    string? PublicReplyText, bool RequireFollow, string? FollowNoticeText, string? FollowButtonText);
public record KeywordConflict(Guid AutomationId, string Keyword, string AllKeywords, bool MatchAll, List<ResponseDto> Responses, ConflictSettings Settings);

public static class FollowUpRules
{
    public const int MaxHours = 23;   // Instagram's 24h messaging window; valid values: 1..23 (or null = disabled)
    public static bool IsValid(int? hours) => hours is null || (hours >= 1 && hours <= MaxHours);
}

public static class AutomationValidator
{
    // Limits follow Instagram/Meta messaging limits as I know them; adjust if BoxAPI/Meta reject your content.
    public const int MaxKeywords = 20, MaxKeywordLen = 100, MaxResponses = 10;
    public const int MaxTextLen = 1000, MaxButtons = 3, MaxButtonTitle = 20, MaxPosts = 50, MaxPublicReplyLen = 1000, MaxShowcaseCards = 10, MaxVariants = 4;
    private static readonly JsonSerializerOptions J = new() { PropertyNameCaseInsensitive = true };

    public static List<string> Validate(AutomationDto d)
    {
        var e = new List<string>();
        var kws = KeywordMatcher.SplitKeywords(d.Keywords ?? "").Distinct().ToList();
        if (kws.Count == 0 && !d.MatchAll) e.Add("حداقل یک کلمه کلیدی لازم است");
        if (kws.Count > MaxKeywords) e.Add($"حداکثر {MaxKeywords} کلمه کلیدی مجاز است");
        if (kws.Any(k => k.Length > MaxKeywordLen)) e.Add($"هر کلمه کلیدی حداکثر {MaxKeywordLen} کاراکتر باشد");
        if (!Enum.IsDefined(d.TriggerType)) e.Add("نوع تریگر نامعتبر است");
        if (!Enum.IsDefined(d.MatchType)) e.Add("نوع تطبیق نامعتبر است");
        if (!FollowUpRules.IsValid(d.FollowUpAfterHours)) e.Add($"زمان پیگیری باید بین ۱ تا {FollowUpRules.MaxHours} ساعت باشد");
        if (d.FollowUpText?.Length > MaxTextLen) e.Add("متن پیگیری بیش از حد طولانی است");
        if (!Enum.IsDefined(d.DmScope)) e.Add("محدوده‌ی دایرکت نامعتبر است");
        if (!Enum.IsDefined(d.CommentScope)) e.Add("محدوده‌ی کامنت نامعتبر است");
        if (d.TriggerType == TriggerType.Comment && d.CommentScope == CommentScope.SpecificPosts)
        {
            var ids = (d.PostIds ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
            if (ids.Count == 0) e.Add("حداقل یک پست انتخاب کنید");
            if (ids.Count > MaxPosts) e.Add($"حداکثر {MaxPosts} پست قابل انتخاب است");
        }
        if (d.FollowNoticeText?.Length > MaxTextLen) e.Add("متن پیام فالو بیش از حد طولانی است");
        if (d.FollowButtonText?.Length > MaxButtonTitle) e.Add($"متن دکمه‌ی فالو حداکثر {MaxButtonTitle} کاراکتر");

        var wantPublic = false; var wantDm = true;
        if (d.TriggerType == TriggerType.Comment)
        {
            if (d.ReplyChannel == 0 || (d.ReplyChannel & ~(ReplyChannel.Comment | ReplyChannel.Dm)) != 0)
            { e.Add("محل پاسخ باید کامنت، دایرکت یا هر دو باشد"); return e; }
            wantPublic = d.ReplyChannel.HasFlag(ReplyChannel.Comment);
            wantDm = d.ReplyChannel.HasFlag(ReplyChannel.Dm);
            if (wantPublic && string.IsNullOrWhiteSpace(d.PublicReplyText)) e.Add("متن پاسخ زیر کامنت را وارد کنید");
            if (d.PublicReplyText?.Length > MaxPublicReplyLen) e.Add($"پاسخ زیر کامنت حداکثر {MaxPublicReplyLen} کاراکتر");
            if ((d.PublicReplyVariants?.Count ?? 0) > MaxVariants) e.Add($"حداکثر {MaxVariants} متن جایگزین برای پاسخ زیر کامنت مجاز است");
            if (d.PublicReplyVariants?.Any(v => v?.Length > MaxPublicReplyLen) == true) e.Add($"هر متن جایگزین حداکثر {MaxPublicReplyLen} کاراکتر");
        }
        if (!wantDm) return e;                       // comment-only automation: no DM messages needed

        if (d.Responses is null || d.Responses.Count == 0) { e.Add("حداقل یک پاسخ لازم است"); return e; }
        if (d.Responses.Count > MaxResponses) e.Add($"حداکثر {MaxResponses} پاسخ مجاز است");

        for (var i = 0; i < d.Responses.Count; i++)
        {
            var r = d.Responses[i];
            var p = $"پاسخ {i + 1}: ";
            if (string.IsNullOrWhiteSpace(r.Content)) { e.Add(p + "محتوا خالی است"); continue; }
            switch (r.MessageType)
            {
                case MessageType.Text:
                    if (r.Content.Length > MaxTextLen) e.Add(p + $"متن حداکثر {MaxTextLen} کاراکتر");
                    break;
                case MessageType.Image:
                    if (!Uri.TryCreate(r.Content.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
                        e.Add(p + "آدرس تصویر باید https باشد");
                    break;
                case MessageType.Audio:
                case MessageType.Video:
                    if (!Uri.TryCreate(r.Content.Trim(), UriKind.Absolute, out var mu) || mu.Scheme != Uri.UriSchemeHttps)
                        e.Add(p + "آدرس فایل باید https باشد (فایل را آپلود کنید)");
                    break;
                case MessageType.Button:
                    ValidateButtons(r.Content, p, e);
                    break;
                case MessageType.Showcase:
                    ValidateShowcase(r.Content, p, e);
                    break;
                default: e.Add(p + "نوع پیام نامعتبر است"); break;
            }
        }
        return e;
    }

    private static void ValidateShowcase(string json, string p, List<string> e)
    {
        ShowcaseContent? sc;
        try { sc = JsonSerializer.Deserialize<ShowcaseContent>(json, J); }
        catch (JsonException) { e.Add(p + "JSON ویترین نامعتبر است"); return; }
        if (sc?.Elements is null || sc.Elements.Count == 0 || sc.Elements.Count > MaxShowcaseCards)
        { e.Add(p + $"ویترین باید بین ۱ تا {MaxShowcaseCards} کارت داشته باشد"); return; }
        for (var i = 0; i < sc.Elements.Count; i++)
        {
            var c = sc.Elements[i]; var q = p + $"کارت {i + 1}: ";
            if (string.IsNullOrWhiteSpace(c.Title)) e.Add(q + "عنوان لازم است");
            if (!Uri.TryCreate(c.ImageUrl, UriKind.Absolute, out var iu) || iu.Scheme != Uri.UriSchemeHttps) e.Add(q + "تصویر کارت لازم است (آپلود کنید)");
            if (c.Buttons is { Count: > 0 })
            {
                if (c.Buttons.Count > MaxButtons) e.Add(q + $"حداکثر {MaxButtons} دکمه");
                foreach (var b in c.Buttons)
                {
                    if (string.IsNullOrWhiteSpace(b.Title) || b.Title.Length > MaxButtonTitle) e.Add(q + $"عنوان دکمه حداکثر {MaxButtonTitle} کاراکتر");
                    if (b.Type == "web_url" ? !(Uri.TryCreate(b.Url, UriKind.Absolute, out var bu) && bu.Scheme == Uri.UriSchemeHttps)
                        : true)
                        e.Add(q + "دکمهٔ ویترین فقط می‌تواند لینک https باشد");
                }
            }
        }
    }

    private static void ValidateButtons(string json, string p, List<string> e)
    {
        ButtonContent? bc;
        try { bc = JsonSerializer.Deserialize<ButtonContent>(json, J); }
        catch (JsonException) { e.Add(p + "JSON دکمه‌ها نامعتبر است"); return; }
        if (bc is null || string.IsNullOrWhiteSpace(bc.Message)) { e.Add(p + "متن پیام دکمه‌دار خالی است"); return; }
        if (bc.Message.Length > MaxTextLen) e.Add(p + "متن پیام بیش از حد طولانی است");
        if (bc.Buttons is null || bc.Buttons.Count == 0 || bc.Buttons.Count > MaxButtons)
        { e.Add(p + $"تعداد دکمه‌ها باید بین ۱ تا {MaxButtons} باشد"); return; }
        foreach (var b in bc.Buttons)
        {
            if (string.IsNullOrWhiteSpace(b.Title) || b.Title.Length > MaxButtonTitle) e.Add(p + $"عنوان دکمه حداکثر {MaxButtonTitle} کاراکتر");
            if (b.Type == "web_url")
            {
                if (!Uri.TryCreate(b.Url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) e.Add(p + "لینک دکمه باید https باشد");
            }
            else if (b.Type == "postback")
            {
                if (b.Payload is null || !b.Payload.StartsWith(ButtonPayloads.Say, StringComparison.Ordinal)
                    || string.IsNullOrWhiteSpace(b.Payload[ButtonPayloads.Say.Length..]) || b.Payload.Length - ButtonPayloads.Say.Length > ButtonPayloads.MaxSayText)
                    e.Add(p + $"متن دکمه باید بین ۱ تا {ButtonPayloads.MaxSayText} حرف باشد");
            }
            else e.Add(p + "نوع دکمه فقط web_url یا postback");
        }
    }
}

[ApiController, Route("api/automations"), Authorize]
public class AutomationsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AccessGuard _guard;
    private readonly InstaSaaS.Application.Billing.PlanLimitsService _limits;
    public AutomationsController(AppDbContext db, AccessGuard guard, InstaSaaS.Application.Billing.PlanLimitsService limits) { _db = db; _guard = guard; _limits = limits; }

    private static ObjectResult Locked(PlanFeatures f) => new(new { error = $"«{InstaSaaS.Application.Billing.FeatureNames.Title(f)}» در پلن فعلی شما فعال نیست. برای استفاده، پلن را ارتقا بده.", code = "feature_locked", feature = f.ToString() }) { StatusCode = 403 };

    // Features the plan does not include can't be added to an automation (existing ones keep working after a downgrade).
    private async Task<IActionResult?> PlanFeatureCheckAsync(AutomationDto dto, CancellationToken ct)
    {
        var f = (await _limits.ForTenantAsync(Tid, ct)).Features;
        if ((dto.RequireFollow || (dto.Responses?.Any(r => r.RequireFollow) ?? false)) && !f.HasFlag(PlanFeatures.FollowGate)) return Locked(PlanFeatures.FollowGate);
        if (dto.TriggerType == TriggerType.Dm && dto.DmScope == DmScope.StoryReplyOnly && !f.HasFlag(PlanFeatures.StoryReply)) return Locked(PlanFeatures.StoryReply);
        if ((dto.Responses?.Any(r => r.MessageType == MessageType.Showcase) ?? false) && !f.HasFlag(PlanFeatures.Showcase)) return Locked(PlanFeatures.Showcase);
        return null;
    }

    private async Task<IActionResult?> ActiveLimitAsync(Guid? exceptId, CancellationToken ct)
    {
        var max = (await _limits.ForTenantAsync(Tid, ct)).MaxActiveAutomations;
        var active = await _db.Automations.CountAsync(a => a.IsActive && a.Id != (exceptId ?? Guid.Empty), ct);
        return active >= max ? StatusCode(429, new { code = "plan_limit", error = $"سقف اتوماسیون‌های فعال پلن شما ({max}) پر شده است. یکی را غیرفعال کن یا پلن را ارتقا بده." }) : null;
    }

    // Delegates need the matching permission (direct vs comment automations) on the automation's page.
    private async Task<bool> MayAsync(Guid accountId, TriggerType t, CancellationToken ct) =>
        await _guard.HasAnyAsync(User, accountId, AccessGuard.ForTrigger(t), ct);

    private Guid Tid => Guid.Parse(User.FindFirst("tid")!.Value);

    // Tenant isolation comes from AppDbContext global query filters (InstagramAccount / Automation).

    [Authorize(Policy = "AnyOrDelegate"), HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid? accountId, CancellationToken ct)
    {
        var q = _db.Automations.AsNoTracking().Include(a => a.Responses).AsQueryable();
        if (accountId is not null) q = q.Where(a => a.AccountId == accountId);
        else if (AccessGuard.IsDelegate(User)) return Ok(Array.Empty<object>());
        var list = await q.OrderBy(a => a.Priority).ThenBy(a => a.Id).ToListAsync(ct);
        if (AccessGuard.IsDelegate(User))
        {
            var perms = await _guard.PermsAsync(User, accountId!.Value, ct);
            list = list.Where(a => (perms & AccessGuard.ForTrigger(a.TriggerType)) != 0).ToList();
        }
        return Ok(list.Select(ToView));
    }

    [Authorize(Policy = "AnyOrDelegate"), HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var a = await _db.Automations.AsNoTracking().Include(x => x.Responses).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        if (!await MayAsync(a.AccountId, a.TriggerType, ct)) return Forbid();
        return Ok(ToView(a));
    }

    [Authorize(Policy = "AdminOrDelegate"), HttpPost]
    public async Task<IActionResult> Create(AutomationDto dto, CancellationToken ct)
    {
        if (!await MayAsync(dto.AccountId, dto.TriggerType, ct)) return Forbid();
        var errors = AutomationValidator.Validate(dto);
        if (errors.Count > 0) return BadRequest(new { errors });
        var mediaErrors = await MediaErrorsAsync(dto, ct);
        if (mediaErrors.Count > 0) return BadRequest(new { errors = mediaErrors });

        var account = await _db.InstagramAccounts.FirstOrDefaultAsync(a => a.Id == dto.AccountId, ct);
        if (account is null) return NotFound(new { error = "پیج پیدا نشد" });

        if (await PlanFeatureCheckAsync(dto, ct) is { } locked) return locked;
        if (dto.IsActive && await ActiveLimitAsync(null, ct) is { } full) return full;

        var kws = KeywordMatcher.SplitKeywords(dto.Keywords).Distinct().ToList();
        var conflicts = await ConflictsAsync(dto, kws, Guid.Empty, ct);
        if (conflicts.Count > 0) return Conflict(new { error = "کلمه‌ی کلیدی تکراری", conflicts });
        var a = new Automation { AccountId = dto.AccountId };
        Apply(a, dto, kws);
        _db.Automations.Add(a);
        await _db.SaveChangesAsync(ct);

        return Ok(new { automation = ToView(a), warnings = await WarningsAsync(dto, kws, a.Id, ct) });
    }

    // Full replace: the dashboard sends the whole automation including its responses.
    [Authorize(Policy = "AdminOrDelegate"), HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, AutomationDto dto, CancellationToken ct)
    {
        if (AccessGuard.IsDelegate(User))
        {
            var cur = await _db.Automations.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.AccountId, x.TriggerType }).FirstOrDefaultAsync(ct);
            if (cur is null) return NotFound();
            if (!await MayAsync(cur.AccountId, cur.TriggerType, ct) || !await MayAsync(cur.AccountId, dto.TriggerType, ct) || dto.AccountId != cur.AccountId) return Forbid();
        }
        var errors = AutomationValidator.Validate(dto);
        if (errors.Count > 0) return BadRequest(new { errors });
        var mediaErrors = await MediaErrorsAsync(dto, ct);
        if (mediaErrors.Count > 0) return BadRequest(new { errors = mediaErrors });

        var a = await _db.Automations.Include(x => x.Responses).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        if (a.AccountId != dto.AccountId) return BadRequest(new { error = "پیج یک اتوماسیون قابل تغییر نیست" });
        if (await PlanFeatureCheckAsync(dto, ct) is { } locked) return locked;
        if (dto.IsActive && !a.IsActive && await ActiveLimitAsync(id, ct) is { } full) return full;

        var kws = KeywordMatcher.SplitKeywords(dto.Keywords).Distinct().ToList();
        var conflicts = await ConflictsAsync(dto, kws, id, ct);
        if (conflicts.Count > 0) return Conflict(new { error = "کلمه‌ی کلیدی تکراری", conflicts });
        _db.Responses.RemoveRange(a.Responses);
        a.Responses.Clear();
        Apply(a, dto, kws);
        // New Response rows already carry a generated Guid key, so EF would treat them as existing (Modified) and the
        // UPDATE would hit 0 rows (DbUpdateConcurrencyException). Mark them as Added explicitly.
        foreach (var r in a.Responses) _db.Entry(r).State = EntityState.Added;
        await _db.SaveChangesAsync(ct);

        return Ok(new { automation = ToView(a), warnings = await WarningsAsync(dto, kws, a.Id, ct) });
    }

    // Live check for the wizard: is any keyword already used by another active automation? (409 body of Create/Update has the same shape)
    [Authorize(Policy = "AdminOrDelegate"), HttpPost("conflicts")]
    public async Task<IActionResult> CheckConflicts(AutomationDto dto, [FromQuery] Guid? id, CancellationToken ct)
    {
        if (!await MayAsync(dto.AccountId, dto.TriggerType, ct)) return Forbid();
        var kws = KeywordMatcher.SplitKeywords(dto.Keywords ?? "").Distinct().ToList();
        return Ok(new { conflicts = await ConflictsAsync(dto, kws, id ?? Guid.Empty, ct), overlaps = await OverlapsAsync(dto, kws, id ?? Guid.Empty, ct) });
    }

    [Authorize(Policy = "AdminOrDelegate"), HttpPatch("{id:guid}/active")]
    public async Task<IActionResult> SetActive(Guid id, SetActiveDto dto, CancellationToken ct)
    {
        var a = await _db.Automations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return NotFound();
        if (!await MayAsync(a.AccountId, a.TriggerType, ct)) return Forbid();
        if (dto.IsActive && !a.IsActive && await ActiveLimitAsync(id, ct) is { } full) return full;
        a.IsActive = dto.IsActive;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize(Policy = "AdminOrDelegate"), HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var a = await _db.Automations.FirstOrDefaultAsync(x => x.Id == id, ct);   // filter guarantees same tenant
        if (a is null) return NotFound();
        if (!await MayAsync(a.AccountId, a.TriggerType, ct)) return Forbid();
        _db.Automations.Remove(a);                                                  // responses cascade
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static void Apply(Automation a, AutomationDto dto, List<string> kws)
    {
        a.TriggerType = dto.TriggerType;
        a.Keywords = string.Join(",", kws);
        a.MatchType = dto.MatchType;
        a.Priority = dto.Priority;
        a.FollowUpAfterHours = dto.FollowUpAfterHours;
        a.FollowUpText = string.IsNullOrWhiteSpace(dto.FollowUpText) ? null : dto.FollowUpText.Trim();
        a.IsActive = dto.IsActive;
        a.DmScope = dto.DmScope;
        a.CommentScope = dto.CommentScope;
        a.PostIds = string.Join(",", (dto.PostIds ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct());
        a.MatchAll = dto.MatchAll;
        a.ReplyChannel = dto.TriggerType == TriggerType.Comment ? dto.ReplyChannel : ReplyChannel.Dm;
        a.PublicReplyText = string.IsNullOrWhiteSpace(dto.PublicReplyText) ? null : dto.PublicReplyText.Trim();
        var extras = (dto.PublicReplyVariants ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().Take(AutomationValidator.MaxVariants).ToList();
        a.PublicReplyVariants = dto.TriggerType == TriggerType.Comment && extras.Count > 0 ? System.Text.Json.JsonSerializer.Serialize(extras) : null;
        a.RequireFollow = dto.RequireFollow;
        a.FollowNoticeText = string.IsNullOrWhiteSpace(dto.FollowNoticeText) ? null : dto.FollowNoticeText.Trim();
        a.FollowButtonText = string.IsNullOrWhiteSpace(dto.FollowButtonText) ? null : dto.FollowButtonText.Trim();
        var i = 0;
        foreach (var r in dto.Responses ?? new())
            a.Responses.Add(new Response { MessageType = r.MessageType, Content = r.Content.Trim(), RequireFollow = r.RequireFollow, SortOrder = i++ });
    }

    private static AutomationView ToView(Automation a) => new(
        a.Id, a.AccountId, a.TriggerType, a.Keywords, a.MatchType, a.Priority, a.FollowUpAfterHours, a.FollowUpText, a.IsActive,
        a.Responses.OrderBy(r => r.SortOrder).Select(r => new ResponseDto(r.MessageType, r.Content, r.RequireFollow)).ToList(),
        a.DmScope, a.CommentScope, AutomationScope.SplitIds(a.PostIds).ToList(), a.MatchAll, a.ReplyChannel,
        a.PublicReplyText, a.RequireFollow, a.FollowNoticeText, a.FollowButtonText,
        AutomationScope.PublicTexts(new Automation { PublicReplyVariants = a.PublicReplyVariants }));

    // Overlapping keywords are legal but ambiguous: lowest Priority wins. Warn instead of blocking.
    // Images / audio / video must be files uploaded through /api/uploads by THIS tenant (external links are not accepted).
    private async Task<List<string>> MediaErrorsAsync(AutomationDto dto, CancellationToken ct)
    {
        var errs = new List<string>();
        var wanted = new List<(string Url, string Kind)>();
        var jo = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        foreach (var r in dto.Responses ?? new())
            switch (r.MessageType)
            {
                case MessageType.Image: wanted.Add((r.Content.Trim(), "image")); break;
                case MessageType.Audio: wanted.Add((r.Content.Trim(), "audio")); break;
                case MessageType.Video: wanted.Add((r.Content.Trim(), "video")); break;
                case MessageType.Showcase:
                    var sc = JsonSerializer.Deserialize<ShowcaseContent>(r.Content, jo);
                    foreach (var c in sc?.Elements ?? new()) wanted.Add((c.ImageUrl, "image"));
                    break;
            }
        foreach (var (url, kind) in wanted.Distinct())
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.AbsolutePath.StartsWith("/media/", StringComparison.Ordinal))
            { errs.Add("فقط فایل‌های آپلودشده مجاز هستند (لینک خارجی قبول نمی‌شود)"); continue; }
            var name = u.AbsolutePath["/media/".Length..];
            if (!await _db.MediaFiles.AnyAsync(m => m.StoredName == name && m.TenantId == Tid && m.Kind == kind, ct))
                errs.Add("یکی از فایل‌ها پیدا نشد؛ دوباره آپلود کنید");
        }
        return errs.Distinct().ToList();
    }

    private static bool ScopesOverlap(AutomationDto d, Automation o)
    {
        if (d.TriggerType == TriggerType.Dm) return true;      // story replies are messages too
        var dIds = (d.PostIds ?? new()).Select(x => x.Trim()).ToHashSet();
        return (d.CommentScope, o.CommentScope) switch
        {
            (CommentScope.Live, CommentScope.Live) => true,
            (CommentScope.Live, _) or (_, CommentScope.Live) => false,
            (CommentScope.SpecificPosts, CommentScope.SpecificPosts) => AutomationScope.SplitIds(o.PostIds).Any(dIds.Contains),
            _ => true                                           // all-posts overlaps with everything non-live
        };
    }

    // Hard conflicts: another active automation (same page/trigger/overlapping scope) already uses one of the same keywords.
    // "Any message" automations never block saving; they are reported by OverlapsAsync as information.
    private Task<List<KeywordConflict>> ConflictsAsync(AutomationDto dto, List<string> kws, Guid selfId, CancellationToken ct) =>
        FindAsync(dto, kws, selfId, matchAllSide: false, ct);

    // Soft overlaps: either side is "any message", so one customer message can trigger both automations.
    private Task<List<KeywordConflict>> OverlapsAsync(AutomationDto dto, List<string> kws, Guid selfId, CancellationToken ct) =>
        FindAsync(dto, kws, selfId, matchAllSide: true, ct);

    private async Task<List<KeywordConflict>> FindAsync(AutomationDto dto, List<string> kws, Guid selfId, bool matchAllSide, CancellationToken ct)
    {
        var res = new List<KeywordConflict>();
        var others = await _db.Automations.AsNoTracking().Include(a => a.Responses)
            .Where(a => a.AccountId == dto.AccountId && a.TriggerType == dto.TriggerType && a.IsActive && a.Id != selfId).ToListAsync(ct);
        foreach (var o in others)
        {
            if (!ScopesOverlap(dto, o)) continue;
            var anySide = dto.MatchAll || o.MatchAll;
            if (anySide != matchAllSide) continue;
            var shared = anySide ? new List<string> { "*" } : KeywordMatcher.SplitKeywords(o.Keywords).Intersect(kws).ToList();
            if (shared.Count == 0) continue;
            var view = o.Responses.OrderBy(r => r.SortOrder).Select(r => new ResponseDto(r.MessageType, r.Content, r.RequireFollow)).ToList();
            var settings = new ConflictSettings(o.DmScope, o.CommentScope, (o.PostIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Length,
                o.ReplyChannel, o.PublicReplyText, o.RequireFollow, o.FollowNoticeText, o.FollowButtonText);
            foreach (var k in shared) res.Add(new KeywordConflict(o.Id, k, o.Keywords, o.MatchAll, view, settings));
        }
        return res;
    }

    private async Task<List<string>> WarningsAsync(AutomationDto dto, List<string> kws, Guid selfId, CancellationToken ct)
    {
        var w = new List<string>();
        if (dto.TriggerType == TriggerType.Comment && dto.FollowUpAfterHours is > 0)
            w.Add("پیگیری خودکار برای اتوماسیون‌های کامنتی ممکن است توسط اینستاگرام رد شود.");
        return w;
    }
}

public record LogView(long Id, Guid AccountId, string EventType, string Status, string? ErrorMessage, DateTime CreatedAt);

[ApiController, Route("api/logs"), Authorize(Policy = "AnyMember")]
public class LogsController : ControllerBase
{
    private readonly AppDbContext _db;
    public LogsController(AppDbContext db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid? accountId, [FromQuery] string? status,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        pageSize = Math.Clamp(pageSize, 1, 100);
        page = Math.Max(page, 1);

        // Logs have no TenantId column; scope through the tenant's own (filtered) accounts.
        var mine = _db.InstagramAccounts.Select(a => a.Id);
        var q = _db.Logs.AsNoTracking().Where(l => mine.Contains(l.AccountId));
        if (accountId is not null) q = q.Where(l => l.AccountId == accountId);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(l => l.Status == status);

        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(l => l.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(l => new LogView(l.Id, l.AccountId, l.EventType, l.Status, l.ErrorMessage, l.CreatedAt)).ToListAsync(ct);
        return Ok(new { total, page, pageSize, items });
    }
}

// Simple numbers for the reports tab: replies sent (by channel) and followers won through the follow-gate.
[ApiController, Route("api/reports"), Authorize(Policy = "AnyMember")]
public class ReportsController : ControllerBase
{
    private readonly AppDbContext _db;
    public ReportsController(AppDbContext db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] Guid accountId, [FromQuery] int days = 30, CancellationToken ct = default)
    {
        var acc = await _db.InstagramAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId, ct);   // tenant filter applies
        if (acc is null) return NotFound();
        var since = DateTime.UtcNow.AddDays(-Math.Clamp(days, 1, 365));
        var dm = await _db.Logs.CountAsync(l => l.AccountId == accountId && l.Status == "ok" && l.EventType == "Dm" && l.CreatedAt >= since, ct);
        var comment = await _db.Logs.CountAsync(l => l.AccountId == accountId && l.Status == "ok" && l.EventType == "Comment" && l.CreatedAt >= since, ct);
        var gained = await _db.FollowChecks.Where(c => c.AccountId == accountId && c.Converted && c.CreatedAt >= since).Select(c => c.SenderIgId).Distinct().CountAsync(ct);   // people, not checks
        return Ok(new { days = Math.Clamp(days, 1, 365), dmReplies = dm, commentReplies = comment, followersGained = gained });
    }
}
