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
        var client = UntrustedProxyMonitor.ClientAddress(context);
        var sharedProxyAddress = UntrustedProxyMonitor.IsViaUntrustedProxy(context);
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
        var isLocalOrLan = shield.IsLocalOrLan(client, loopbackOnly: false);
        var isAllowedByIpList = ipAccess.IsExplicitlyAllowed(client);

        if (settings.OnlyLocalMode)
        {
            var isPublicInvoice = settings.AllowPublicInvoiceLinksInOnlyLocal && isPublicInvoicePath;
            var isAllowedForOnlyLocal = !settings.StrictLoopbackOnly && isAllowedByIpList;

            if (!isPublicInvoice && !shield.IsLocalOrLan(client, settings.StrictLoopbackOnly) && !isAllowedForOnlyLocal)
            {
                logger.LogWarning("Dış IP erişimi engellendi (Only-Local / IP Listesi dışı): {Ip} -> {Path}", IpAccessPolicy.FormatAddress(client), path);
                await RejectAsync(context, StatusCodes.Status403Forbidden, "ACCESS_DENIED", "Sisteme erişiminiz yok.");
                return;
            }
        }

        if (ExploitProbePaths.Any(p => path.Contains(p, StringComparison.OrdinalIgnoreCase)))
        {
            await StrikeAsync("Scanner", $"Zararlı tarama isteği: {path}", immediateBan: true);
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
                await StrikeAsync("WebCopy", $"Site kopyalama / tarama aracı engellendi ({ua})", immediateBan: true);
                await RejectAsync(context, StatusCodes.Status403Forbidden, "WEBCOPY_BLOCKED", "Otomatik site kopyalama ve tarama araçlarına izin verilmez.");
                return;
            }

            if (!hasApiAuth && !isHealth && !isPublicInvoicePath
                && (context.Request.Path.StartsWithSegments("/app", StringComparison.OrdinalIgnoreCase) || context.Request.Path == "/")
                && ScraperAgentsOnUi.Any(sig => ua.Contains(sig, StringComparison.OrdinalIgnoreCase)))
            {
                await StrikeAsync("Scraper", $"Yetkisiz içerik kazıma aracı ({ua})");
                await RejectAsync(context, StatusCodes.Status403Forbidden, "SCRAPER_BLOCKED", "Otomatik içerik indirme araçlarına izin verilmez.");
                return;
            }

            if (!sharedProxyAddress && !hasApiAuth && !isHealth && !isAsset && !isLocalOrLan && !isAllowedByIpList
                && shield.CheckVelocityExceeded(ip, maxRequestsPer15Sec: 60))
            {
                await StrikeAsync("CrawlerBurst", "Kısa sürede olağan dışı tarama / kopyalama hızı algılandı");
                await RejectAsync(context, StatusCodes.Status429TooManyRequests, "CRAWL_RATE_LIMITED", "Çok hızlı toplu istek tespit edildi; erişiminiz geçici olarak sınırlandırıldı.");
                return;
            }
        }

        await next(context);

        var status = context.Response.StatusCode;
        var ipAccessRejected = context.Items.ContainsKey("IpAccessRejected");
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
            await StrikeAsync("Spam", $"Art arda HTTP {status} denemesi");
        }

        Task StrikeAsync(string category, string reason, bool immediateBan = false) => sharedProxyAddress
            ? Task.CompletedTask
            : shield.RecordStrikeAsync(ip, category, reason, path, ua, immediateBan, CancellationToken.None);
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
