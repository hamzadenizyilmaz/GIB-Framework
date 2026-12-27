using System.Net;
using GIBFramework.Services.Security;

namespace GIBFramework.Middleware;

public sealed class SecurityShieldMiddleware(
    RequestDelegate next,
    SecurityShieldService shield,
    IpAccessPolicy ipAccess,
    ILogger<SecurityShieldMiddleware> logger)
{
    private static readonly string[] AlwaysBlockedCopierAgents =
    [
        "WebCopy", "CyotekWebCopy", "HTTrack", "SiteSucker", "Offline Explorer", "Teleport Pro", "WebZIP",
        "BlackWidow", "WebStripper", "PageDown", "archive.org_bot", "ia_archiver", "nikto", "sqlmap",
        "nuclei", "zgrab", "masscan", "gobuster", "dirbuster", "feroxbuster", "wpscan", "acunetix", "nessus",
    ];

    private static readonly string[] ScraperAgentsOnUi =
    [
        "python-requests", "python-urllib", "aiohttp", "httpx", "scrapy", "go-http-client",
        "libwww-perl", "java/", "wget/", "curl/", "apache-httpclient", "okhttp", "mechanize",
    ];

    private static readonly string[] ExploitProbePaths =
    [
        "/.env", "/.git", "/wp-login.php", "/wp-admin", "/xmlrpc.php", "/phpmyadmin", "/pma",
        "/cgi-bin", "/etc/passwd", "/.aws/", "/boaform", "/vendor/phpunit", "/.well-known/security.txt.bak",
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        await shield.EnsureLoadedAsync(context.RequestAborted);
        var settings = shield.GetSettings();
        var ip = context.Connection.RemoteIpAddress;
        var path = context.Request.Path.Value ?? string.Empty;
        var ua = context.Request.Headers.UserAgent.ToString();

        if (HttpMethods.IsTrace(context.Request.Method) || string.Equals(context.Request.Method, "TRACK", StringComparison.OrdinalIgnoreCase))
        {
            await RejectAsync(context, StatusCodes.Status405MethodNotAllowed, "METHOD_NOT_ALLOWED", "Bu HTTP yöntemine izin verilmez.");
            return;
        }

        if (shield.GetActiveBan(ip) is { } ban)
        {
            logger.LogDebug("Yasaklı IP engellendi ({Category}): {Ip}", ban.Category, ip);
            await RejectAsync(context, StatusCodes.Status403Forbidden, "ACCESS_DENIED", "Sisteme erişiminiz yok.");
            return;
        }

        var isPublicInvoicePath = context.Request.Path.StartsWithSegments("/f", StringComparison.OrdinalIgnoreCase);
        var isLocalOrLan = shield.IsLocalOrLan(ip, loopbackOnly: false);
        var isAllowedByIpList = ipAccess.IsExplicitlyAllowed(ip);

        if (settings.OnlyLocalMode)
        {
            // When AllowPublicInvoiceLinksInOnlyLocal is enabled, customer /f/... links are always exempted
            // (including when StrictLoopbackOnly is enabled).
            var isPublicInvoice = settings.AllowPublicInvoiceLinksInOnlyLocal && isPublicInvoicePath;
            var isAllowedForOnlyLocal = !settings.StrictLoopbackOnly && isAllowedByIpList;

            if (!isPublicInvoice && !shield.IsLocalOrLan(ip, settings.StrictLoopbackOnly) && !isAllowedForOnlyLocal)
            {
                logger.LogWarning("Dış IP erişimi engellendi (Only-Local / IP Listesi dışı): {Ip} -> {Path}", IpAccessPolicy.FormatAddress(ip), path);
                await RejectAsync(context, StatusCodes.Status403Forbidden, "ACCESS_DENIED", "Sisteme erişiminiz yok.");
                return;
            }
        }

        if (ExploitProbePaths.Any(p => path.Contains(p, StringComparison.OrdinalIgnoreCase)))
        {
            await shield.RecordStrikeAsync(ip, "Scanner", $"Zararlı tarama isteği: {path}", path, ua, immediateBan: true, CancellationToken.None);
            await RejectAsync(context, StatusCodes.Status403Forbidden, "SCANNER_BLOCKED", "Güvenlik ihlali algılandı.");
            return;
        }

        var hasApiAuth = context.Request.Headers.ContainsKey("X-Api-Key") || context.Request.Headers.ContainsKey("Authorization");
        var isHealth = context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);
        var isAsset = context.Request.Path.StartsWithSegments("/app/assets", StringComparison.OrdinalIgnoreCase);

        if (settings.AntiWebCopyEnabled)
        {
            if (AlwaysBlockedCopierAgents.Any(sig => ua.Contains(sig, StringComparison.OrdinalIgnoreCase)))
            {
                await shield.RecordStrikeAsync(ip, "WebCopy", $"Site kopyalama / tarama aracı engellendi ({ua})", path, ua, immediateBan: true, CancellationToken.None);
                await RejectAsync(context, StatusCodes.Status403Forbidden, "WEBCOPY_BLOCKED", "Otomatik site kopyalama ve tarama araçlarına izin verilmez.");
                return;
            }

            // Do NOT block customer /f/... invoice links with ScraperAgentsOnUi (mobile download managers / previewers use okhttp, java/, etc.)
            if (!hasApiAuth && !isHealth && !isPublicInvoicePath
                && (context.Request.Path.StartsWithSegments("/app", StringComparison.OrdinalIgnoreCase) || context.Request.Path == "/")
                && ScraperAgentsOnUi.Any(sig => ua.Contains(sig, StringComparison.OrdinalIgnoreCase)))
            {
                await shield.RecordStrikeAsync(ip, "Scraper", $"Yetkisiz içerik kazıma aracı ({ua})", path, ua, immediateBan: false, CancellationToken.None);
                await RejectAsync(context, StatusCodes.Status403Forbidden, "SCRAPER_BLOCKED", "Otomatik içerik indirme araçlarına izin verilmez.");
                return;
            }

            // Skip velocity check for authenticated API callers, health probes, static assets, local/LAN, and explicitly allowed IPs.
            if (!hasApiAuth && !isHealth && !isAsset && !isLocalOrLan && !isAllowedByIpList
                && shield.CheckVelocityExceeded(ip, maxRequestsPer15Sec: 60))
            {
                await shield.RecordStrikeAsync(ip, "CrawlerBurst", "Kısa sürede olağan dışı tarama / kopyalama hızı algılandı", path, ua, immediateBan: false, CancellationToken.None);
                await RejectAsync(context, StatusCodes.Status429TooManyRequests, "CRAWL_RATE_LIMITED", "Çok hızlı toplu istek tespit edildi; erişiminiz geçici olarak sınırlandırıldı.");
                return;
            }
        }

        await next(context);

        var status = context.Response.StatusCode;
        var ipAccessRejected = context.Items.ContainsKey("IpAccessRejected");
        // Do NOT auto-ban trusted IPs, authenticated/Bearer callers, /f/... customer links (which have dedicated 5-attempt code lockout),
        // or requests already rejected by IpAccessPolicy.
        if (status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden or StatusCodes.Status404NotFound
            && context.User.Identity?.IsAuthenticated != true
            && !hasApiAuth
            && !isAsset
            && !isPublicInvoicePath
            && !isLocalOrLan
            && !isAllowedByIpList
            && !ipAccessRejected
            && !path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase)
            && !path.Equals("/robots.txt", StringComparison.OrdinalIgnoreCase))
        {
            await shield.RecordStrikeAsync(ip, "Spam", $"Art arda HTTP {status} denemesi", path, ua, immediateBan: false, CancellationToken.None);
        }
    }

    private static Task RejectAsync(HttpContext context, int statusCode, string code, string title)
    {
        context.Response.StatusCode = statusCode;
        context.Response.Headers.CacheControl = "no-store";
        if (!context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            return ApiProblem.WriteAsync(context, statusCode, code, title);
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; sandbox";
        var safeTitle = WebUtility.HtmlEncode(title);
        return context.Response.WriteAsync($"""
            <!doctype html><html lang="tr"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>Erişim Engellendi</title>
            <body style="margin:0;min-height:100vh;display:grid;place-items:center;background:#1c3934;color:#fff;font-family:system-ui,sans-serif;padding:24px;text-align:center">
              <div style="max-width:460px;background:rgba(255,255,255,.08);padding:32px;border-radius:16px">
                <h1 style="margin:0 0 12px;font-size:28px">403</h1>
                <p style="margin:0;line-height:1.6;opacity:.92">{safeTitle}</p>
              </div>
            </body></html>
            """);
    }
}
