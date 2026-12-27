using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GIBFramework.Services.Documents;

public sealed partial class GibHtmlPdfConverter(IHostEnvironment host, IConfiguration config, ILogger<GibHtmlPdfConverter> logger)
{
    private static readonly SemaphoreSlim Gate = new(2, 2);

    private static readonly string[] SystemCandidatePaths =
    [
        @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
        @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
        "/usr/bin/google-chrome",
        "/usr/bin/chromium",
        "/usr/bin/chromium-browser",
    ];

    public bool IsAvailable => FindBrowser() is not null;

    public async Task<byte[]?> TryConvertAsync(string gibHtml, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(gibHtml))
        {
            return null;
        }

        var browser = FindBrowser();
        if (browser is null)
        {
            return null;
        }

        var prepared = PrepareForPdf(gibHtml);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(prepared))).ToLowerInvariant();
        var workRoot = ResolveWorkRoot();
        var cacheDir = Path.Combine(workRoot, "cache");
        Directory.CreateDirectory(cacheDir);
        var cachedPdf = Path.Combine(cacheDir, hash + ".pdf");

        if (File.Exists(cachedPdf))
        {
            try
            {
                var cached = await File.ReadAllBytesAsync(cachedPdf, ct);
                if (IsValidPdf(cached))
                {
                    return cached;
                }
            }
            catch (IOException)
            {
                // Fall through to fresh conversion.
            }
        }

        await Gate.WaitAsync(ct);
        var jobDir = Path.Combine(workRoot, "job-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (File.Exists(cachedPdf))
            {
                var cached = await File.ReadAllBytesAsync(cachedPdf, ct);
                if (IsValidPdf(cached))
                {
                    return cached;
                }
            }

            Directory.CreateDirectory(jobDir);
            var htmlPath = Path.Combine(jobDir, "invoice.html");
            var pdfPath = Path.Combine(jobDir, "invoice.pdf");
            var profileDir = Path.Combine(jobDir, "profile");
            var crashDir = Path.Combine(jobDir, "crashes");
            var tempDir = Path.Combine(jobDir, "tmp");
            Directory.CreateDirectory(profileDir);
            Directory.CreateDirectory(crashDir);
            Directory.CreateDirectory(tempDir);

            await File.WriteAllTextAsync(htmlPath, prepared, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct);

            var psi = new ProcessStartInfo
            {
                FileName = browser,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = jobDir,
            };
            psi.Environment["USERPROFILE"] = profileDir;
            psi.Environment["LOCALAPPDATA"] = profileDir;
            psi.Environment["APPDATA"] = profileDir;
            psi.Environment["HOME"] = profileDir;
            psi.Environment["TEMP"] = tempDir;
            psi.Environment["TMP"] = tempDir;
            psi.ArgumentList.Add("--headless=new");
            psi.ArgumentList.Add("--disable-gpu");
            psi.ArgumentList.Add("--no-sandbox");
            psi.ArgumentList.Add("--disable-dev-shm-usage");
            psi.ArgumentList.Add("--disable-extensions");
            psi.ArgumentList.Add("--disable-background-networking");
            psi.ArgumentList.Add("--disable-sync");
            psi.ArgumentList.Add("--no-first-run");
            psi.ArgumentList.Add("--no-default-browser-check");
            psi.ArgumentList.Add("--disable-crash-reporter");
            psi.ArgumentList.Add("--crash-dumps-dir=" + crashDir);
            psi.ArgumentList.Add("--user-data-dir=" + profileDir);
            // Belge içeriği güvenilmezdir; dönüştürücü ağa çıkmaz.
            psi.ArgumentList.Add("--host-resolver-rules=MAP * ~NOTFOUND");
            psi.ArgumentList.Add("--no-pdf-header-footer");
            psi.ArgumentList.Add("--print-to-pdf=" + pdfPath);
            psi.ArgumentList.Add(new Uri(htmlPath).AbsoluteUri);

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            string stderrText = string.Empty;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(18));
            try
            {
                var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
                var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
                await proc.WaitForExitAsync(timeoutCts.Token);
                var outputs = await Task.WhenAll(stderrTask, stdoutTask);
                stderrText = outputs[0];
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                if (ct.IsCancellationRequested) throw;
                logger.LogWarning("GİB HTML→PDF dönüşümü zaman aşımına uğradı.");
                return null;
            }

            if (!File.Exists(pdfPath))
            {
                logger.LogWarning("GİB HTML→PDF çıktısı oluşturulamadı (rc={ExitCode}, stderr={Stderr}).", proc.ExitCode, stderrText.Length > 400 ? stderrText[..400] : stderrText);
                return null;
            }

            var bytes = await File.ReadAllBytesAsync(pdfPath, ct);
            if (!IsValidPdf(bytes))
            {
                return null;
            }

            try
            {
                var tmpCache = Path.Combine(cacheDir, $"{hash}.{Guid.NewGuid():N}.tmp");
                await File.WriteAllBytesAsync(tmpCache, bytes, CancellationToken.None);
                File.Move(tmpCache, cachedPdf, overwrite: true);
            }
            catch (IOException)
            {
                // Best-effort cache write.
            }

            return bytes;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "GİB HTML→PDF dönüşümü başarısız; yerel PDF şablonuna düşülüyor.");
            return null;
        }
        finally
        {
            Gate.Release();
            TryDeleteDirectory(jobDir);
        }
    }

    private string ResolveWorkRoot()
    {
        var appData = Path.Combine(host.ContentRootPath, "App_Data", "pdf-work");
        try
        {
            Directory.CreateDirectory(appData);
            return appData;
        }
        catch (Exception)
        {
            var fallback = Path.Combine(Path.GetTempPath(), "gibframework-pdf");
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }

    private string? FindBrowser()
    {
        var configured = config["PdfRenderer:BrowserPath"] ?? Environment.GetEnvironmentVariable("GIB_PDF_BROWSER_PATH");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var resolved = Path.IsPathRooted(configured)
                ? configured
                : Path.GetFullPath(Path.Combine(host.ContentRootPath, configured));
            if (File.Exists(resolved))
            {
                return resolved;
            }
        }

        var localCandidates = new List<string>
        {
            Path.Combine(host.ContentRootPath, "tools", "chrome", "chrome.exe"),
            Path.Combine(host.ContentRootPath, "tools", "chrome", "chrome"),
        };
        if (Directory.GetParent(host.ContentRootPath)?.FullName is { Length: > 0 } parentDir)
        {
            localCandidates.Add(Path.Combine(parentDir, "tools", "chrome", "chrome.exe"));
            localCandidates.Add(Path.Combine(parentDir, "tools", "chrome", "chrome"));
        }

        foreach (var candidate in localCandidates.Concat(SystemCandidatePaths))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    private static bool IsValidPdf(byte[] bytes) =>
        bytes.Length > 100 && bytes[0] == (byte)'%' && bytes[1] == (byte)'P' && bytes[2] == (byte)'D' && bytes[3] == (byte)'F';

    private static string PrepareForPdf(string raw)
    {
        var html = CfEmailLinkRegex().Replace(raw, m => System.Net.WebUtility.HtmlEncode(DecodeCfEmail(m.Groups[1].Value)));
        html = CfEmailSpanRegex().Replace(html, m => System.Net.WebUtility.HtmlEncode(DecodeCfEmail(m.Groups[1].Value)));
        html = CfScriptRegex().Replace(html, string.Empty);
        html = html.Replace("<!--email_off-->", string.Empty, StringComparison.OrdinalIgnoreCase)
                   .Replace("<!--/email_off-->", string.Empty, StringComparison.OrdinalIgnoreCase);

        // Belge file:// adresinden açılır: çerçeve, bağlantı ve yerel dosya yükleyemez. Karekodu üreten satır içi betik çalışabilir.
        const string policy = """<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src data:; font-src data:; base-uri 'none'; form-action 'none'">""";
        html = RefreshRegex().Replace(html, string.Empty);
        var head = HeadRegex().Match(html);
        html = head.Success ? html.Insert(head.Index + head.Length, policy) : policy + html;
        const string printCss = """
            <style data-gib-pdf="1">
            @page { size: A4 portrait; margin: 8mm; }
            html, body { background: #fff !important; margin: 0 !important; padding: 0 !important; -webkit-print-color-adjust: exact !important; print-color-adjust: exact !important; }
            body > table, body > div, body > center > table { margin-left: auto !important; margin-right: auto !important; }
            </style>
            """;

        var headIdx = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return headIdx >= 0 ? html.Insert(headIdx, printCss) : printCss + html;
    }

    private static string DecodeCfEmail(string hex)
    {
        if (string.IsNullOrEmpty(hex) || hex.Length < 4 || hex.Length % 2 != 0) return string.Empty;
        if (!byte.TryParse(hex.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, null, out var key)) return string.Empty;
        var sb = new StringBuilder(hex.Length / 2);
        for (var i = 2; i < hex.Length; i += 2)
        {
            if (byte.TryParse(hex.AsSpan(i, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
                sb.Append((char)(b ^ key));
        }
        return sb.ToString();
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Ignore locked Chrome profile cleanup hiccups.
        }
    }

    [GeneratedRegex(@"<a\b[^>]*data-cfemail=[""']([0-9a-fA-F]+)[""'][^>]*>[\s\S]*?</a>", RegexOptions.IgnoreCase)]
    private static partial Regex CfEmailLinkRegex();

    [GeneratedRegex(@"<span\b[^>]*data-cfemail=[""']([0-9a-fA-F]+)[""'][^>]*>[\s\S]*?</span>", RegexOptions.IgnoreCase)]
    private static partial Regex CfEmailSpanRegex();

    [GeneratedRegex(@"<meta\b[^>]*http-equiv\s*=\s*[""']?\s*refresh[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex RefreshRegex();

    [GeneratedRegex(@"<head\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HeadRegex();

    [GeneratedRegex(@"<script\b[^>]*\/cdn-cgi\/scripts\/[^>]*>[\s\S]*?</script>", RegexOptions.IgnoreCase)]
    private static partial Regex CfScriptRegex();
}
