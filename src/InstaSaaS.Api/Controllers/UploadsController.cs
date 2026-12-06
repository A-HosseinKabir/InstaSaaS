// Customer uploads (image / audio / video). Files are stored on OUR server and served from /media/<name>;
// the public URL of such a file is what we hand to BoxAPI (send_image / send_attachment / send_generic_template).
using InstaSaaS.Domain;
using InstaSaaS.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InstaSaaS.Api;

public class UploadOptions
{
    public string? Directory { get; set; }          // default: <content root>/storage/uploads (put it on a persistent disk in production)
    public string? PublicBaseUrl { get; set; }      // e.g. https://api.example.com ; default: Billing:PublicApiBaseUrl, then the request host
    public int TenantQuotaMb { get; set; } = 300;

    public static string ResolveDirectory(string? configured, string contentRoot) =>
        string.IsNullOrWhiteSpace(configured) ? Path.Combine(contentRoot, "storage", "uploads") : Path.GetFullPath(configured, contentRoot);
}

public static class MediaRules
{
    // Limits follow BoxAPI/Meta: images PNG/JPEG 8 MB; audio AAC/M4A/WAV/MP4, video MP4/OGG/AVI/MOV/WEBM, 25 MB each.
    public static readonly Dictionary<string, (string[] Ext, long MaxBytes)> Kinds = new()
    {
        ["image"] = (new[] { ".png", ".jpg", ".jpeg" }, 8L * 1024 * 1024),
        ["audio"] = (new[] { ".aac", ".m4a", ".wav", ".mp4" }, 25L * 1024 * 1024),
        ["video"] = (new[] { ".mp4", ".ogg", ".avi", ".mov", ".webm" }, 25L * 1024 * 1024),
    };

    public static bool LooksLikeImage(byte[] head, string ext) =>
        ext == ".png" ? head.Length >= 8 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47
                      : head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF;
}

[ApiController, Route("api/uploads"), Authorize(Policy = "AdminOrDelegate")]
public class UploadsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly UploadOptions _opt;
    private readonly IConfiguration _cfg;
    private readonly IWebHostEnvironment _env;
    public UploadsController(AppDbContext db, IOptions<UploadOptions> opt, IConfiguration cfg, IWebHostEnvironment env)
    { _db = db; _opt = opt.Value; _cfg = cfg; _env = env; }

    private Guid Tid => Guid.Parse(User.FindFirst("tid")!.Value);

    private string PublicBase() =>
        (!string.IsNullOrWhiteSpace(_opt.PublicBaseUrl) ? _opt.PublicBaseUrl
         : !string.IsNullOrWhiteSpace(_cfg["Billing:PublicApiBaseUrl"]) ? _cfg["Billing:PublicApiBaseUrl"]
         : $"{Request.Scheme}://{Request.Host}")!.TrimEnd('/');

    // Instagram's servers download the file from this URL, so a loopback/private host can never work.
    public static bool IsReachableFromInternet(string baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && u.Host != "localhost" && !u.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
        && !(System.Net.IPAddress.TryParse(u.Host, out var ip) && (System.Net.IPAddress.IsLoopback(ip)
             || ip.ToString().StartsWith("10.") || ip.ToString().StartsWith("192.168.") || ip.ToString().StartsWith("172.")));

    public static string UrlFor(string publicBase, string storedName) => $"{publicBase}/media/{storedName}";

    [HttpPost, RequestSizeLimit(30 * 1024 * 1024)]
    public async Task<IActionResult> Upload([FromForm] IFormFile file, [FromForm] string kind, CancellationToken ct)
    {
        kind = (kind ?? "").ToLowerInvariant();
        if (!MediaRules.Kinds.TryGetValue(kind, out var rule)) return BadRequest(new { error = "نوع فایل نامعتبر است" });
        if (file is null || file.Length == 0) return BadRequest(new { error = "فایلی ارسال نشده است" });
        if (file.Length > rule.MaxBytes) return BadRequest(new { error = $"حجم فایل بیش از {rule.MaxBytes / 1024 / 1024} مگابایت است" });

        var ext = Path.GetExtension(file.FileName ?? "").ToLowerInvariant();
        if (!rule.Ext.Contains(ext)) return BadRequest(new { error = "فرمت فایل پشتیبانی نمی‌شود. فرمت‌های مجاز: " + string.Join("، ", rule.Ext) });

        var used = await _db.MediaFiles.Where(m => m.TenantId == Tid).SumAsync(m => (long?)m.SizeBytes, ct) ?? 0;
        if (used + file.Length > _opt.TenantQuotaMb * 1024L * 1024) return StatusCode(429, new { code = "plan_limit", error = "فضای ذخیره‌سازی شما پر شده است" });

        var dir = UploadOptions.ResolveDirectory(_opt.Directory, _env.ContentRootPath);
        Directory.CreateDirectory(dir);
        var stored = Guid.NewGuid().ToString("N") + ext;
        var path = Path.Combine(dir, stored);

        await using (var fs = System.IO.File.Create(path))
            await file.CopyToAsync(fs, ct);

        if (kind == "image")
        {
            var head = new byte[8];
            await using var rs = System.IO.File.OpenRead(path);
            var n = await rs.ReadAsync(head, ct);
            if (!MediaRules.LooksLikeImage(head[..n], ext)) { rs.Close(); System.IO.File.Delete(path); return BadRequest(new { error = "فایل تصویر معتبر نیست" }); }
        }

        var m = new MediaFile { TenantId = Tid, StoredName = stored, OriginalName = Path.GetFileName(file.FileName ?? "")[..Math.Min(200, Path.GetFileName(file.FileName ?? "").Length)], Kind = kind, SizeBytes = file.Length };
        _db.MediaFiles.Add(m);
        await _db.SaveChangesAsync(ct);
        var pub = PublicBase();
        return Ok(new
        {
            id = m.Id, kind, url = UrlFor(pub, stored), size = m.SizeBytes,
            warning = IsReachableFromInternet(pub) ? null
                : "آدرس عمومی سرور (Uploads:PublicBaseUrl) از اینترنت در دسترس نیست؛ اینستاگرام نمی‌تواند این فایل را دریافت کند."
        });
    }

    [Authorize(Policy = "AnyOrDelegate"), HttpGet("usage")]
    public async Task<IActionResult> Usage(CancellationToken ct)
    {
        var used = await _db.MediaFiles.Where(m => m.TenantId == Tid).SumAsync(m => (long?)m.SizeBytes, ct) ?? 0;
        return Ok(new { usedBytes = used, quotaBytes = _opt.TenantQuotaMb * 1024L * 1024 });
    }
}
