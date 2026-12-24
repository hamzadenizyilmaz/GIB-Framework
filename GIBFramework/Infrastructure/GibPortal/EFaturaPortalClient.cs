using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GIBFramework.Services.Compliance;

namespace GIBFramework.Infrastructure.GibPortal;

public sealed record EFaturaTestUser(string UserCode, string Password);

public sealed record EFaturaLoginResult(string Token, string TaxId, string Title, string UserCode);

public sealed record EFaturaPortalDocumentRow(
    string Uuid,
    string? DocumentNumber,
    string? CounterpartyTaxId,
    string? CounterpartyTitle,
    string? DocumentDate,
    string? ProfileId,
    string? InvoiceType,
    string? Status,
    string Direction,
    JsonElement Raw);

public sealed partial class EFaturaPortalClient(IHttpClientFactory httpFactory, EFaturaOptions options)
{
    public const string HttpClientName = "EFaturaPortal";
    private const string DefaultTestSuggestType = "3333333300";
    private const string DefaultTestPassword = "1";

    private Uri TestBaseUri()
    {
        var uri = EFaturaOptions.ValidateLoginUrl(options.TestLoginUrl, "test.efatura.gov.tr");
        var text = uri.AbsoluteUri;
        return new Uri(text.EndsWith('/') ? text : text + "/");
    }

    public async Task<EFaturaTestUser> SuggestTestUserAsync(CancellationToken ct)
    {
        var body = await PostFormAsync(
            "kullanici-oner?cmd=EFATURAGB_KULLANICI_ONER",
            new Dictionary<string, string> { ["type"] = DefaultTestSuggestType },
            ct);

        using var doc = ParseJson(body);
        var root = doc.RootElement;
        if (!root.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True
            || !root.TryGetProperty("data", out var data)
            || !data.TryGetProperty("userId", out var uid)
            || uid.GetString() is not { Length: > 0 } userCode)
        {
            var msg = root.TryGetProperty("msg", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            throw new GibPortalException(string.IsNullOrWhiteSpace(msg) ? "GİB e-Fatura test kullanıcısı alınamadı." : msg);
        }

        return new EFaturaTestUser(userCode.Trim(), DefaultTestPassword);
    }

    public async Task<EFaturaLoginResult> LoginTestAsync(string userCode, string password, CancellationToken ct)
    {
        var path = $"eyeks?eyekscommand=login&username={Uri.EscapeDataString(userCode)}&password1={Uri.EscapeDataString(password)}&password2=1";
        var body = await PostFormAsync(path, [], ct);

        var (success, msg, redirect) = ParseEyeksResponse(body);
        if (!success || string.IsNullOrWhiteSpace(redirect))
        {
            throw new GibPortalException(string.IsNullOrWhiteSpace(msg) ? "GİB e-Fatura test portalı girişi başarısız oldu." : msg);
        }

        var qs = ParseQuery(redirect);
        if (!qs.TryGetValue("TOKEN", out var token) || string.IsNullOrWhiteSpace(token))
        {
            throw new GibPortalException("GİB e-Fatura portalı oturum anahtarı döndürmedi.");
        }

        await EnsureAccountActiveAsync(token, ct);

        var taxId = qs.TryGetValue("VERGINO", out var vkn) && !string.IsNullOrWhiteSpace(vkn)
            ? vkn
            : qs.TryGetValue("TCKIMLIKNO", out var tc) && !string.IsNullOrWhiteSpace(tc)
                ? tc
                : userCode;
        var title = qs.TryGetValue("USERNAME", out var uname) && !string.IsNullOrWhiteSpace(uname)
            ? uname.Replace('+', ' ').Trim()
            : userCode;
        var resolvedUser = qs.TryGetValue("USERID", out var uid) && !string.IsNullOrWhiteSpace(uid) ? uid : userCode;

        return new EFaturaLoginResult(token, taxId, title, resolvedUser);
    }

    public async Task LogoutTestAsync(string token, CancellationToken ct)
    {
        try
        {
            await PostFormAsync($"eyeks?eyekscommand=logout&TOKEN={Uri.EscapeDataString(token)}", [], ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Best-effort remote logout; local session is always cleared.
        }
    }

    public async Task<IReadOnlyList<EFaturaPortalDocumentRow>> ListOutgoingAsync(string token, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var body = await PostFormAsync(
            $"dispatch?cmd=EFATURAGB_AYRINTILI_FATURA_LISTELE&TOKEN={Uri.EscapeDataString(token)}",
            new Dictionary<string, string>
            {
                ["baslangicTarihi"] = from.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture),
                ["bitisTarihi"] = to.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture),
                ["start"] = "0",
                ["limit"] = "250",
            },
            ct);

        using var doc = ParseJson(body);
        var rows = new List<EFaturaPortalDocumentRow>();
        if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var uuid = Str(item, "faturaUUID") ?? Str(item, "uuid");
                if (string.IsNullOrWhiteSpace(uuid)) continue;
                var zarf = Str(item, "zarfDurum");
                var aciklama = Str(item, "zarfDurumAciklama");
                var statusText = !string.IsNullOrWhiteSpace(zarf) && !string.IsNullOrWhiteSpace(aciklama)
                    ? $"{zarf} | {aciklama}"
                    : zarf ?? Str(item, "responseCode") ?? Str(item, "durum") ?? "Gönderildi";
                rows.Add(new EFaturaPortalDocumentRow(
                    Uuid: uuid,
                    DocumentNumber: Str(item, "faturaId"),
                    CounterpartyTaxId: StrOrNum(item, "aliciTcknVkn"),
                    CounterpartyTitle: Str(item, "aliciUnvan"),
                    DocumentDate: Str(item, "kesimTarihi"),
                    ProfileId: Str(item, "profileId"),
                    InvoiceType: Str(item, "faturaTuru")?.Replace('ı', 'I').Replace('i', 'I').ToUpperInvariant(),
                    Status: statusText,
                    Direction: "Outgoing",
                    Raw: item.Clone()));
            }
        }
        return rows;
    }

    public async Task<IReadOnlyList<EFaturaPortalDocumentRow>> ListIncomingAsync(string token, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var body = await PostFormAsync(
            $"dispatch?cmd=EFATURAPK_UYGULAMA_YANITLI_FATURA_LISTELE&TOKEN={Uri.EscapeDataString(token)}",
            new Dictionary<string, string>
            {
                ["baslangicTarihi"] = from.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture),
                ["bitisTarihi"] = to.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture),
                ["start"] = "0",
                ["limit"] = "250",
            },
            ct);

        using var doc = ParseJson(body);
        var rows = new List<EFaturaPortalDocumentRow>();
        if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var uuid = Str(item, "pk_invoiceUuid") ?? Str(item, "faturaUUID");
                if (string.IsNullOrWhiteSpace(uuid)) continue;
                var profile = Str(item, "pk_profileId");
                var responseCode = Str(item, "pk_responseCode");
                var responseState = StrOrNum(item, "pk_responseState");
                var statusText = !string.IsNullOrWhiteSpace(responseCode)
                    ? responseCode
                    : responseState switch
                    {
                        "1" => "Kabul Edildi",
                        "2" => "Reddedildi",
                        "0" when string.Equals(profile, "TICARIFATURA", StringComparison.OrdinalIgnoreCase) => "Ticari · Yanıt Bekliyor",
                        _ => "Alındı",
                    };
                rows.Add(new EFaturaPortalDocumentRow(
                    Uuid: uuid,
                    DocumentNumber: Str(item, "pk_invoiceId"),
                    CounterpartyTaxId: StrOrNum(item, "pk_senderContact"),
                    CounterpartyTitle: Str(item, "pk_senderName"),
                    DocumentDate: Str(item, "pk_issueDate"),
                    ProfileId: profile,
                    InvoiceType: Str(item, "pk_invoiceTypeCode"),
                    Status: statusText,
                    Direction: "Incoming",
                    Raw: item.Clone()));
            }
        }
        return rows;
    }

    public async Task<string> GetDocumentHtmlAsync(string token, string uuid, bool incoming, string? docType, CancellationToken ct)
    {
        var path = incoming
            ? $"dispatch?cmd=EFATURAPK_FATURA_GOSTER&TOKEN={Uri.EscapeDataString(token)}&pk_invoiceUuid={Uri.EscapeDataString(uuid)}&pk_tur={Uri.EscapeDataString(docType ?? "TEMELFATURA")}"
            : $"dispatch?cmd=EFATURAGB_FATURA_GOSTER&TOKEN={Uri.EscapeDataString(token)}&faturaUUID={Uri.EscapeDataString(uuid)}&tur={Uri.EscapeDataString(docType ?? "SATIS")}";
        return await GetTextAsync(path, ct);
    }

    public async Task<IReadOnlyList<LivePkEntry>> FetchRegisteredInvoiceUsersAsync(string token, CancellationToken ct)
    {
        var body = await PostFormAsync(
            $"dispatch?cmd=EFATURA_KAYITLI_LISTESI_LISTELE&TOKEN={Uri.EscapeDataString(token)}",
            new Dictionary<string, string> { ["start"] = "0", ["limit"] = "100000" },
            ct);

        using var doc = ParseJson(body);
        var list = new List<LivePkEntry>();
        if (!doc.RootElement.TryGetProperty("data", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return list;

        var fallbackCreated = DateTimeOffset.UtcNow.AddDays(-1);
        foreach (var item in arr.EnumerateArray())
        {
            // GİB UserList 1.1 kılavuzu §4-15: yalnızca INVOICE (e-Fatura) posta kutusu dikkate alınır; DESPATCH_ADVICE hariçtir.
            var docType = Str(item, "docType");
            if (!string.Equals(docType, "INVOICE", StringComparison.OrdinalIgnoreCase)) continue;
            var id = Str(item, "identifier");
            var alias = Str(item, "alias");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(alias)) continue;
            var title = Str(item, "title");
            var createdText = Str(item, "aliasCreationTime") ?? Str(item, "firstCreationTime");
            var created = DateTimeOffset.TryParse(createdText, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeLocal, out var parsed)
                ? parsed
                : fallbackCreated;
            list.Add(new LivePkEntry(id, alias, title, created));
        }

        return list;
    }

    private async Task<string> GetTextAsync(string relativePath, CancellationToken ct)
    {
        var client = httpFactory.CreateClient(HttpClientName);
        var url = new Uri(TestBaseUri(), relativePath);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, timeout.Token);
            var text = await res.Content.ReadAsStringAsync(timeout.Token);
            if (!res.IsSuccessStatusCode)
            {
                throw new GibPortalException($"GİB e-Fatura Portal HTTP {(int)res.StatusCode} yanıtı döndürdü.");
            }
            return text;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new GibPortalException("GİB e-Fatura Portal zaman aşımına uğradı.");
        }
        catch (HttpRequestException ex)
        {
            throw new GibPortalException($"GİB e-Fatura Portal bağlantısı kurulamadı: {ex.Message}");
        }
    }

    private static string? Str(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? StrOrNum(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        };
    }

    private async Task EnsureAccountActiveAsync(string token, CancellationToken ct)
    {
        var checkBody = await PostFormAsync($"dispatch?cmd=EFATURA_CHECK_ACCOUNT&TOKEN={Uri.EscapeDataString(token)}", [], ct);
        try
        {
            using var doc = ParseJson(checkBody);
            var active = doc.RootElement.TryGetProperty("data", out var data)
                && data.TryGetProperty("userType", out var ut)
                && string.Equals(ut.GetString(), "ACTIVE", StringComparison.OrdinalIgnoreCase);
            if (!active)
            {
                await PostFormAsync($"dispatch?cmd=EFATURA_ACCOUNT_ACTIVATE&TOKEN={Uri.EscapeDataString(token)}", [], ct);
            }
        }
        catch (GibPortalException)
        {
            // Ignore non-JSON check responses when token is already valid.
        }
    }

    private async Task<string> PostFormAsync(string relativePath, Dictionary<string, string> form, CancellationToken ct)
    {
        var client = httpFactory.CreateClient(HttpClientName);
        var url = new Uri(TestBaseUri(), relativePath);
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new FormUrlEncodedContent(form),
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, timeout.Token);
            var text = await res.Content.ReadAsStringAsync(timeout.Token);
            if (!res.IsSuccessStatusCode)
            {
                throw new GibPortalException($"GİB e-Fatura Portal HTTP {(int)res.StatusCode} yanıtı döndürdü.");
            }

            return text;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new GibPortalException("GİB e-Fatura Portal zaman aşımına uğradı.");
        }
        catch (HttpRequestException ex)
        {
            throw new GibPortalException($"GİB e-Fatura Portal bağlantısı kurulamadı: {ex.Message}");
        }
    }

    private static JsonDocument ParseJson(string body)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            var (success, msg, _) = ParseEyeksResponse(body);
            if (!success && !string.IsNullOrWhiteSpace(msg))
            {
                throw new GibPortalException(msg);
            }
            throw new GibPortalException("GİB e-Fatura Portal yanıtı beklenmeyen biçimde geldi.");
        }
    }

    private static (bool Success, string? Message, string? Redirect) ParseEyeksResponse(string body)
    {
        var successMatch = EyeksSuccessRegex().Match(body);
        var success = successMatch.Success && string.Equals(successMatch.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        var msgMatch = EyeksMsgRegex().Match(body);
        var redirectMatch = EyeksRedirectRegex().Match(body);
        return (
            success,
            msgMatch.Success ? UnescapeJsString(msgMatch.Groups[1].Value) : null,
            redirectMatch.Success ? UnescapeJsString(redirectMatch.Groups[1].Value) : null);
    }

    private static string UnescapeJsString(string raw) =>
        raw.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);

    private static Dictionary<string, string> ParseQuery(string redirect)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var qIndex = redirect.IndexOf('?');
        if (qIndex < 0 || qIndex + 1 >= redirect.Length) return result;
        foreach (var part in redirect[(qIndex + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var key = WebUtility.UrlDecode(part[..eq]);
            var value = WebUtility.UrlDecode(part[(eq + 1)..]);
            result[key] = value;
        }
        return result;
    }

    [GeneratedRegex(@"success\s*:\s*(true|false)", RegexOptions.IgnoreCase)]
    private static partial Regex EyeksSuccessRegex();

    [GeneratedRegex(@"msg\s*:\s*""((?:\\.|[^""])*)""")]
    private static partial Regex EyeksMsgRegex();

    [GeneratedRegex(@"redirect\s*:\s*""((?:\\.|[^""])*)""")]
    private static partial Regex EyeksRedirectRegex();
}
