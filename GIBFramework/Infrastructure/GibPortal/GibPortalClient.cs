using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace GIBFramework.Infrastructure.GibPortal;

public sealed class GibPortalException(string message, bool sessionExpired = false) : Exception(message)
{
    public bool SessionExpired { get; } = sessionExpired;
}

public sealed record GibPortalUserInfo(string TaxId, string Title, string? FirstName, string? LastName, string? TaxOffice, string? City);

public sealed record GibPortalRecipient(string? Title, string? FirstName, string? LastName, string? TaxOffice)
{
    public bool Found => !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(FirstName) || !string.IsNullOrWhiteSpace(LastName);
}

public sealed record GibPortalDocumentRow(
    string Ettn,
    string? DocumentNumber,
    string? RecipientTaxId,
    string? RecipientTitle,
    string? DocumentDate,
    string? ApprovalStatus,
    JsonElement Raw)
{
    public bool IsApproved => ApprovalStatus == GibPortalProtocol.Approved;

    public bool IsDated(DateOnly expected)
    {
        if (string.IsNullOrWhiteSpace(DocumentDate))
            return true;

        var raw = DocumentDate.Trim();
        var space = raw.IndexOf(' ');
        if (space > 0)
            raw = raw[..space];

        return DateOnly.TryParseExact(
            raw,
            ["d-M-yyyy", "dd-MM-yyyy", "d/M/yyyy", "dd/MM/yyyy", "d.M.yyyy", "dd.MM.yyyy", "yyyy-MM-dd"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date) && date == expected;
    }
}

public sealed class GibPortalClient(IHttpClientFactory httpFactory, GibPortalOptions options, ILogger<GibPortalClient> logger)
{
    public const string HttpClientName = "GibPortal";

    private static readonly JsonSerializerOptions PortalJson = new()
    {
    };

    private sealed class SessionState(CookieContainer cookies)
    {
        public CookieContainer Cookies { get; } = cookies;
        public volatile bool PortalReady;
        public long LastUsedTicks = DateTimeOffset.UtcNow.UtcTicks;
    }

    private readonly ConcurrentDictionary<string, SessionState> _sessions = new(StringComparer.Ordinal);

    private SessionState GetOrCreateSession(string token)
    {
        var now = DateTimeOffset.UtcNow.UtcTicks;
        if (_sessions.Count > 128)
        {
            var cutoff = DateTimeOffset.UtcNow.AddHours(-8).UtcTicks;
            foreach (var kv in _sessions)
            {
                if (Interlocked.Read(ref kv.Value.LastUsedTicks) < cutoff)
                {
                    _sessions.TryRemove(kv.Key, out _);
                }
            }
        }

        var state = _sessions.GetOrAdd(token, _ => new SessionState(new CookieContainer()));
        Interlocked.Exchange(ref state.LastUsedTicks, now);
        return state;
    }

    public Uri BaseUri(GibPortalEnvironment environment) =>
        environment == GibPortalEnvironment.Production
            ? ValidateEndpoint(options.ProductionBaseUrl, "earsivportal.efatura.gov.tr")
            : ValidateEndpoint(options.TestBaseUrl, "earsivportaltest.efatura.gov.tr");

    internal static void ValidateEndpoints(GibPortalOptions options)
    {
        ValidateEndpoint(options.ProductionBaseUrl, "earsivportal.efatura.gov.tr");
        ValidateEndpoint(options.TestBaseUrl, "earsivportaltest.efatura.gov.tr");
        if (options.RequestTimeoutSeconds is < 1 or > 120)
            throw new InvalidOperationException("GibPortal:RequestTimeoutSeconds 1 ile 120 arasında olmalıdır.");
    }

    private static Uri ValidateEndpoint(string url, string expectedHost)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IdnHost.Equals(expectedHost, StringComparison.OrdinalIgnoreCase) || !uri.IsDefaultPort
            || uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new InvalidOperationException($"GİB portalı adresi HTTPS üzerinden {expectedHost} olmalıdır.");
        }
        return uri;
    }

    public async Task<string> LoginAsync(GibPortalEnvironment environment, string userCode, string password, CancellationToken ct)
    {
        var session = new SessionState(new CookieContainer());
        var root = await PostAsync(environment, GibPortalProtocol.LoginPath, new Dictionary<string, string>
        {
            ["assoscmd"] = environment == GibPortalEnvironment.Production ? GibPortalProtocol.LoginCommandProduction : GibPortalProtocol.LoginCommandTest,
            ["rtype"] = "json",
            ["userid"] = userCode,
            ["sifre"] = password,
            ["sifre2"] = password,
            ["parola"] = environment == GibPortalEnvironment.Production ? password : GibPortalProtocol.TestUserPassword,
        }, ct, session);

        if (!root.TryGetProperty("token", out var token) || token.ValueKind != JsonValueKind.String || token.GetString() is not { Length: > 0 } value)
        {
            throw new GibPortalException("GİB e-Arşiv Portal girişi başarısız: kullanıcı kodu veya şifre hatalı olabilir.");
        }

        _sessions[value] = session;
        try
        {
            // GİB canlı portalı assos-login çerezlerini /index.jsp?token=... isteğinde oturuma bağlar.
            await BootPortalSessionAsync(environment, value, session, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            _sessions.TryRemove(value, out _);
            throw;
        }

        return value;
    }

    private async Task BootPortalSessionAsync(GibPortalEnvironment environment, string token, SessionState session, CancellationToken ct)
    {
        var baseUri = BaseUri(environment);
        var currentUri = new Uri(baseUri, $"{GibPortalProtocol.IndexPath}?token={Uri.EscapeDataString(token)}");
        using var client = Create(environment);

        for (var hop = 0; hop < 4; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            ApplyPortalHeaders(request, baseUri, currentUri, session, useIndexReferer: false);
            HttpResponseMessage response;
            try
            {
                response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (HttpRequestException)
            {
                throw new GibPortalException($"GİB portal oturumu başlatılamadı ({baseUri.Host}).");
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new GibPortalException($"GİB portalı {options.RequestTimeoutSeconds} saniyede yanıt vermedi ({baseUri.Host}).");
            }

            using (response)
            {
                SaveCookies(session.Cookies, currentUri, response);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                {
                    var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                    if (nextUri.Scheme == Uri.UriSchemeHttps && nextUri.IdnHost.Equals(baseUri.IdnHost, StringComparison.OrdinalIgnoreCase))
                    {
                        currentUri = nextUri;
                        continue;
                    }
                }

                break;
            }
        }

        session.PortalReady = true;
    }

    public async Task<string> SuggestTestUserAsync(CancellationToken ct)
    {
        var root = await PostAsync(GibPortalEnvironment.Test, GibPortalProtocol.EsignPath, new Dictionary<string, string>
        {
            ["assoscmd"] = GibPortalProtocol.SuggestTestUserCommand,
            ["rtype"] = "json",
        }, ct);

        return Str(root, "userid") is { Length: > 0 } userId
            ? userId
            : throw new GibPortalException("GİB test portalında şu an boş test hesabı yok; biraz sonra tekrar deneyin.");
    }

    public async Task LogoutAsync(GibPortalEnvironment environment, string token, CancellationToken ct)
    {
        _sessions.TryGetValue(token, out var session);
        try
        {
            await PostAsync(environment, GibPortalProtocol.LoginPath, new Dictionary<string, string>
            {
                ["assoscmd"] = GibPortalProtocol.LogoutCommand,
                ["rtype"] = "json",
                ["token"] = token,
            }, ct, session);
        }
        catch (GibPortalException)
        {
        }
        finally
        {
            _sessions.TryRemove(token, out _);
        }
    }

    public async Task<JsonElement> DispatchAsync(GibPortalEnvironment environment, string token, string command, string pageName, object payload, CancellationToken ct)
    {
        var session = GetOrCreateSession(token);
        if (!session.PortalReady)
        {
            await BootPortalSessionAsync(environment, token, session, ct);
        }

        var root = await PostAsync(environment, GibPortalProtocol.DispatchPath, new Dictionary<string, string>
        {
            ["cmd"] = command,
            ["callid"] = Guid.NewGuid().ToString(),
            ["pageName"] = pageName,
            ["token"] = token,
            ["jp"] = JsonSerializer.Serialize(payload, PortalJson),
        }, ct, session);

        if (!root.TryGetProperty("data", out var data))
        {
            throw new GibPortalException("GİB portalından beklenmeyen yanıt (data yok).");
        }

        if (data.ValueKind == JsonValueKind.Object)
        {
            var errMsg = NonEmpty(Str(data, "hata"), Str(data, "error"));
            if (errMsg is not null)
            {
                throw new GibPortalException("GİB portalı: " + errMsg, IsExpired(errMsg));
            }
        }
        else if (data.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in data.EnumerateArray())
            {
                if (row.ValueKind == JsonValueKind.Object)
                {
                    var rowErr = NonEmpty(Str(row, "hata"), Str(row, "error"));
                    if (rowErr is not null)
                    {
                        throw new GibPortalException("GİB portalı: " + rowErr, IsExpired(rowErr));
                    }
                }
            }
        }

        return data;
    }

    public async Task<GibPortalUserInfo> GetUserInfoAsync(GibPortalEnvironment env, string token, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.UserInfo, GibPortalProtocol.PageUser, new { }, ct);
        return new GibPortalUserInfo(Str(d, "vknTckn") ?? string.Empty, Str(d, "unvan") ?? string.Empty, Str(d, "ad"), Str(d, "soyad"), Str(d, "vergiDairesi"), Str(d, "il"));
    }

    public async Task<GibPortalRecipient> GetRecipientAsync(GibPortalEnvironment env, string token, string taxId, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.RecipientInfo, GibPortalProtocol.PageInvoice, new Dictionary<string, string> { ["vknTcknn"] = taxId }, ct);
        return new GibPortalRecipient(
            NonEmpty(Str(d, "unvan"), Str(d, "aliciUnvan")),
            NonEmpty(Str(d, "adi"), Str(d, "ad"), Str(d, "aliciAdi")),
            NonEmpty(Str(d, "soyadi"), Str(d, "soyad"), Str(d, "aliciSoyadi")),
            NonEmpty(Str(d, "vergiDairesi"), Str(d, "vergiDairesiAdi")));
    }

    public async Task<Guid?> CreateDraftAsync(GibPortalEnvironment env, string token, IReadOnlyDictionary<string, object?> draft, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.CreateDraft, GibPortalProtocol.PageInvoice, draft, ct);
        var text = d.ValueKind == JsonValueKind.String ? d.GetString() ?? string.Empty : d.ToString();
        if (Guid.TryParse(NonEmpty(Str(d, "ettn"), Str(d, "faturaUuid")), out var ettn) && ettn != Guid.Empty)
        {
            return ettn;
        }
        if (!text.Contains(GibPortalProtocol.CreateSuccessFragment, StringComparison.OrdinalIgnoreCase))
        {
            throw new GibPortalException("GİB portalı taslağı oluşturmadı: " + text, IsExpired(text));
        }
        return null;
    }

    public async Task<IReadOnlyList<GibPortalDocumentRow>> ListDraftsAsync(GibPortalEnvironment env, string token, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var primary = await FetchDraftBatchAsync(env, token, GibPortalProtocol.PageDocuments, GibPortalProtocol.InvoiceKind, from, to, ct);
        if (env != GibPortalEnvironment.Production)
        {
            return primary;
        }

        // GİB canlı portalında belgeler hem "5000/30000" (e-Arşiv Fatura) hem "Buyuk" (e-Arşiv Diğer) tipinde tutulabilir.
        try
        {
            var secondary = await FetchDraftBatchAsync(env, token, GibPortalProtocol.PageDocuments, GibPortalProtocol.InvoiceKindOther, from, to, ct);
            if (secondary.Count > 0)
            {
                var merged = new List<GibPortalDocumentRow>(primary);
                var seen = primary.Select(r => r.Ettn).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var row in secondary)
                {
                    if (seen.Add(row.Ettn)) merged.Add(row);
                }
                return merged;
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Hesap yalnızca 5000/30000 tipini kullanıyorsa birincil sonuç yeterlidir.
        }

        return primary;
    }

    private async Task<IReadOnlyList<GibPortalDocumentRow>> FetchDraftBatchAsync(
        GibPortalEnvironment env, string token, string pageName, string hangiTip, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.ListDrafts, pageName, new Dictionary<string, object>
        {
            ["baslangic"] = PortalDate(from),
            ["bitis"] = PortalDate(to),
            ["hangiTip"] = hangiTip,
        }, ct);

        var items = ExtractArray(d);
        var cookieCount = _sessions.TryGetValue(token, out var st) ? st.Cookies.Count : 0;
        if (env == GibPortalEnvironment.Production)
        {
            logger.LogWarning("GİB Production ListDrafts ({Tip}) {From}..{To}: kind={Kind}, rawCount={Count}, cookies={Cookies}",
                hangiTip, from, to, d.ValueKind, items.Count, cookieCount);
        }
        else
        {
            logger.LogInformation("GİB e-Arşiv ListDrafts ({Env}, {Tip}) {From}..{To}: kind={Kind}, rawCount={Count}",
                env, hangiTip, from, to, d.ValueKind, items.Count);
        }

        return [.. items
            .Select(r => new GibPortalDocumentRow(NonEmpty(Str(r, "ettn"), Str(r, "faturaUuid")) ?? string.Empty,
                Str(r, "belgeNumarasi"), NonEmpty(Str(r, "aliciVknTckn"), Str(r, "vknTckn")), Str(r, "aliciUnvanAdSoyad"),
                NonEmpty(Str(r, "belgeTarihi"), Str(r, "faturaTarihi")), Str(r, "onayDurumu")?.Trim(), r.Clone()))
            .Where(r => Guid.TryParse(r.Ettn, out _))];
    }

    public async Task<IReadOnlyList<JsonElement>> ListIssuedToMeAsync(GibPortalEnvironment env, string token, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.ListIssuedToMe, GibPortalProtocol.PageIssuedToMe, new Dictionary<string, object>
        {
            ["baslangic"] = PortalDate(from),
            ["bitis"] = PortalDate(to),
            ["hourlySearchInterval"] = "NONE",
        }, ct);

        var items = ExtractArray(d);
        var cookieCount = _sessions.TryGetValue(token, out var st) ? st.Cookies.Count : 0;
        if (env == GibPortalEnvironment.Production)
        {
            logger.LogWarning("GİB Production ListIssuedToMe {From}..{To}: kind={Kind}, rawCount={Count}, cookies={Cookies}",
                from, to, d.ValueKind, items.Count, cookieCount);
        }
        else
        {
            logger.LogInformation("GİB e-Arşiv ListIssuedToMe ({Env}) {From}..{To}: kind={Kind}, rawCount={Count}",
                env, from, to, d.ValueKind, items.Count);
        }
        return items;
    }

    private static List<JsonElement> ExtractArray(JsonElement d)
    {
        if (d.ValueKind == JsonValueKind.Array)
        {
            return [.. d.EnumerateArray().Select(r => r.Clone())];
        }

        if (d.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in d.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Array)
                {
                    return [.. prop.Value.EnumerateArray().Select(r => r.Clone())];
                }
            }
        }

        return [];
    }

    public async Task<string> GetPhoneAsync(GibPortalEnvironment env, string token, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.PhoneNumber, GibPortalProtocol.PageDrafts, new { }, ct);
        return Str(d, "telefon") ?? throw new GibPortalException("GİB portalında kayıtlı cep telefonu bulunamadı.");
    }

    public async Task<string> SendSmsAsync(GibPortalEnvironment env, string token, string phone, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.SendSms, GibPortalProtocol.PageSms,
            new Dictionary<string, object> { ["CEPTEL"] = phone, ["KCEPTEL"] = false, ["TIP"] = string.Empty }, ct);
        return Str(d, "oid") ?? throw new GibPortalException("GİB portalı SMS işlem kimliği (oid) döndürmedi.");
    }

    public async Task<bool> VerifySmsAndSignAsync(GibPortalEnvironment env, string token, string code, string oid, IReadOnlyList<GibPortalDocumentRow> rows, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.VerifySmsAndSign, GibPortalProtocol.PageSms, new Dictionary<string, object>
        {
            ["SIFRE"] = code,
            ["OID"] = oid,
            ["OPR"] = 1,
            ["DATA"] = rows.Select(r => r.Raw).ToArray(),
        }, ct);

        return d.ValueKind == JsonValueKind.Object && d.TryGetProperty("sonuc", out var s)
            && (s.ValueKind == JsonValueKind.Number ? s.GetInt32() == 1 : s.GetString() == "1");
    }

    public Task SignWithHsmAsync(GibPortalEnvironment env, string token, IReadOnlyList<GibPortalDocumentRow> rows, CancellationToken ct) =>
        DispatchAsync(env, token, GibPortalProtocol.SignWithHsm, GibPortalProtocol.PageDrafts,
            new Dictionary<string, object> { ["imzalanacaklar"] = rows.Select(r => r.Raw).ToArray() }, ct);

    public async Task<string> GetHtmlAsync(GibPortalEnvironment env, string token, string ettn, bool approved, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.ShowHtml, GibPortalProtocol.PageDrafts,
            new Dictionary<string, string> { ["ettn"] = ettn, ["onayDurumu"] = approved ? GibPortalProtocol.Approved : GibPortalProtocol.NotApproved }, ct);
        return d.ValueKind == JsonValueKind.String ? d.GetString()! : d.ToString();
    }

    public Task DeleteDraftsAsync(GibPortalEnvironment env, string token, IReadOnlyList<GibPortalDocumentRow> rows, string reason, CancellationToken ct) =>
        DispatchAsync(env, token, GibPortalProtocol.DeleteDrafts, GibPortalProtocol.PageDrafts,
            new Dictionary<string, object> { ["silinecekler"] = rows.Select(r => r.Raw).ToArray(), ["aciklama"] = reason }, ct);

    public async Task<string> CreateCancellationRequestAsync(GibPortalEnvironment env, string token, string ettn, string reason, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.CancellationRequest, GibPortalProtocol.PageDocuments, new Dictionary<string, string>
        {
            ["ettn"] = ettn,
            ["onayDurumu"] = GibPortalProtocol.Approved,
            ["belgeTuru"] = "FATURA",
            ["talepAciklama"] = reason,
        }, ct);
        return d.ValueKind == JsonValueKind.String ? d.GetString()! : d.ToString();
    }

    public async Task<string> CreateObjectionAsync(GibPortalEnvironment env, string token, string ettn, string method, string referenceId, DateOnly referenceDate, string reason, CancellationToken ct)
    {
        var d = await DispatchAsync(env, token, GibPortalProtocol.ObjectionRequest, GibPortalProtocol.PageDocuments, new Dictionary<string, string>
        {
            ["ettn"] = ettn,
            ["onayDurumu"] = GibPortalProtocol.Approved,
            ["belgeTuru"] = "FATURA",
            ["itirazYontemi"] = method,
            ["referansBelgeId"] = referenceId,
            ["referansBelgeTarihi"] = PortalDate(referenceDate),
            ["talepAciklama"] = reason,
        }, ct);
        return d.ValueKind == JsonValueKind.String ? d.GetString()! : d.ToString();
    }

    public async Task<byte[]> DownloadZipAsync(GibPortalEnvironment env, string token, string ettn, CancellationToken ct)
    {
        var session = GetOrCreateSession(token);
        if (!session.PortalReady)
        {
            await BootPortalSessionAsync(env, token, session, ct);
        }

        var baseUri = BaseUri(env);
        var url = $"{GibPortalProtocol.DownloadPath}?token={Uri.EscapeDataString(token)}&ettn={Uri.EscapeDataString(ettn)}&belgeTip=FATURA"
            + $"&onayDurumu={Uri.EscapeDataString(GibPortalProtocol.Approved)}&cmd={GibPortalProtocol.DownloadCommand}";
        var requestUri = new Uri(baseUri, url);
        using var client = Create(env);
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        ApplyPortalHeaders(request, baseUri, requestUri, session, useIndexReferer: true);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        SaveCookies(session.Cookies, requestUri, response);
        const int maxBytes = 32 * 1024 * 1024;
        if (response.Content.Headers.ContentLength > maxBytes)
            throw new GibPortalException("GİB belge arşivi boyut sınırını aştı.", false);
        await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, deadline.Token)) > 0)
        {
            if (buffer.Length + read > maxBytes)
                throw new GibPortalException("GİB belge arşivi boyut sınırını aştı.", false);
            buffer.Write(chunk, 0, read);
        }
        var bytes = buffer.ToArray();
        if (!response.IsSuccessStatusCode || bytes.Length < 4 || bytes[0] != 'P' || bytes[1] != 'K')
        {
            var text = Encoding.UTF8.GetString(bytes);
            throw new GibPortalException("GİB portalından belge indirilemedi: " + (text.Length > 300 ? text[..300] : text), IsExpired(text));
        }

        return bytes;
    }

    private static string? NonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    public static string PortalDate(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private HttpClient Create(GibPortalEnvironment environment)
    {
        var client = httpFactory.CreateClient(HttpClientName);
        client.BaseAddress = BaseUri(environment);
        client.Timeout = TimeSpan.FromSeconds(options.RequestTimeoutSeconds);
        client.MaxResponseContentBufferSize = 16 * 1024 * 1024;
        return client;
    }

    private static void ApplyPortalHeaders(HttpRequestMessage request, Uri baseUri, Uri requestUri, SessionState? session, bool useIndexReferer)
    {
        var origin = $"{baseUri.Scheme}://{baseUri.Authority}";
        request.Headers.TryAddWithoutValidation("Origin", origin);
        request.Headers.Referrer = new Uri(baseUri, useIndexReferer ? GibPortalProtocol.IndexPath : GibPortalProtocol.RefererPath);
        if (session is not null)
        {
            var cookieHeader = session.Cookies.GetCookieHeader(requestUri);
            if (!string.IsNullOrEmpty(cookieHeader))
            {
                request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
            }
        }
    }

    private static void SaveCookies(CookieContainer cookies, Uri requestUri, HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            return;
        }

        foreach (var raw in setCookies)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            try
            {
                cookies.SetCookies(requestUri, raw);
            }
            catch (CookieException)
            {
                // GİB yanıtındaki tekil uyumsuz çerez diğer oturum çerezlerini engellememelidir.
            }
        }
    }

    private async Task<JsonElement> PostAsync(GibPortalEnvironment environment, string path, Dictionary<string, string> form, CancellationToken ct, SessionState? session = null)
    {
        var baseUri = BaseUri(environment);
        var requestUri = new Uri(baseUri, path);
        using var client = Create(environment);
        using var content = new FormUrlEncodedContent(form);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded") { CharSet = "UTF-8" };
        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri) { Content = content };
        ApplyPortalHeaders(request, baseUri, requestUri, session, useIndexReferer: session?.PortalReady == true);

        HttpResponseMessage response;
        string body;
        try
        {
            response = await client.SendAsync(request, ct);
            using (response)
            {
                if (session is not null)
                {
                    SaveCookies(session.Cookies, requestUri, response);
                }
                body = await response.Content.ReadAsStringAsync(ct);
            }
        }
        catch (HttpRequestException)
        {
            throw new GibPortalException($"GİB portalına ulaşılamadı veya güvenli yanıt alınamadı ({baseUri.Host}).");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new GibPortalException($"GİB portalı {options.RequestTimeoutSeconds} saniyede yanıt vermedi ({baseUri.Host}).");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new GibPortalException($"GİB portalından JSON olmayan yanıt (HTTP {(int)response.StatusCode}).");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var err) && err.ToString() == "1")
            {
                var (message, expired) = Messages(root);
                throw new GibPortalException("GİB portalı: " + message, expired);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new GibPortalException($"GİB portalı HTTP {(int)response.StatusCode} döndü.");
            }

            return root.Clone();
        }
    }

    private static (string Message, bool Expired) Messages(JsonElement root)
    {
        if (!root.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
        {
            return ("bilinmeyen hata", false);
        }

        var texts = new List<string>();
        var expired = false;
        foreach (var m in messages.EnumerateArray())
        {
            if (m.ValueKind == JsonValueKind.String)
            {
                texts.Add(m.GetString()!);
            }
            else if (m.ValueKind == JsonValueKind.Object)
            {
                texts.Add(Str(m, "text") ?? m.ToString());
                expired |= Str(m, "type") == "4";
            }
        }

        var joined = string.Join(" ", texts);
        return (joined, expired || IsExpired(joined));
    }

    private static bool IsExpired(string text) =>
        text.Contains("zamanaşım", StringComparison.OrdinalIgnoreCase)
        || text.Contains("zaman aşım", StringComparison.OrdinalIgnoreCase)
        || text.Contains("Oturum geçersiz", StringComparison.OrdinalIgnoreCase);

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetRawText(),
                _ => null,
            }
            : null;
}
