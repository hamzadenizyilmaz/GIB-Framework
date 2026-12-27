using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace GIBFramework.Services.Cargo;

public sealed class DirectCarrierApiClient(IHttpClientFactory httpFactory, ILogger<DirectCarrierApiClient> logger)
{
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset ExpiresAt)> _tokenCache = new(StringComparer.OrdinalIgnoreCase);

    public async Task<(bool Connected, int? HttpStatus, string Message)> TestConnectionAsync(
        string carrierCode,
        string brandName,
        string? baseUrl,
        string? accountCode,
        string? apiKey,
        string? apiSecret,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
            return (false, null, $"{brandName} için API adresi tanımlı değil.");

        var root = baseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(root, UriKind.Absolute, out _))
            return (false, null, $"{brandName} API adresi geçersiz.");

        var hasCreds = !string.IsNullOrWhiteSpace(apiKey) || !string.IsNullOrWhiteSpace(accountCode);
        if (!hasCreds)
            return (false, null, $"{brandName} için API anahtarı / kullanıcı bilgisi girilmemiş.");

        try
        {
            if (carrierCode is "DhlEcommerce" or "UpsKargo" or "Navlungo" or "HepsiJet")
            {
                var (okToken, status, tokenOrMsg) = await AcquireAccessTokenAsync(carrierCode, root, accountCode, apiKey, apiSecret, forceRefresh: true, ct);
                return okToken
                    ? (true, status, $"{brandName} resmi OAuth/Token bağlantısı doğrulandı (HTTP {status}).")
                    : (false, status, $"{brandName} kimlik doğrulaması başarısız: {tokenOrMsg}");
            }

            if (carrierCode == "PttKargo")
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{root}/get-warehouse");
                AttachPttHeaders(req, apiKey, apiSecret);
                using var client = httpFactory.CreateClient("CargoApi");
                using var resp = await client.SendAsync(req, ct);
                var code = (int)resp.StatusCode;
                return resp.IsSuccessStatusCode
                    ? (true, code, $"PTT Kargo / PttAVM bağlantısı doğrulandı (HTTP {code}).")
                    : (false, code, $"PTT Kargo API hatası (HTTP {code}). Api-Key ve Access-Token bilgilerini kontrol edin.");
            }

            using var pingReq = new HttpRequestMessage(HttpMethod.Get, root);
            if (!string.IsNullOrWhiteSpace(apiKey))
                pingReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", KargonomiClient.NormalizeToken(apiKey) ?? apiKey.Trim());
            using var http = httpFactory.CreateClient("CargoApi");
            using var pingResp = await http.SendAsync(pingReq, ct);
            var pingCode = (int)pingResp.StatusCode;
            var ok = pingCode is >= 200 and < 500 && pingCode is not (401 or 403);
            return (ok, pingCode, ok
                ? $"{brandName} sunucu erişimi doğrulandı (HTTP {pingCode})."
                : $"{brandName} API kimlik doğrulaması reddedildi (HTTP {pingCode}).");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return (false, null, $"{brandName} API bağlantı hatası: {ex.Message}");
        }
    }

    public async Task<ProviderShipmentResult> CreateShipmentAsync(
        string carrierCode,
        string brandName,
        string? baseUrl,
        string? accountCode,
        string? apiKey,
        string? apiSecret,
        CargoSenderInfo sender,
        CreateCargoShipmentRequest req,
        CancellationToken ct)
    {
        var hasCreds = !string.IsNullOrWhiteSpace(apiKey) || !string.IsNullOrWhiteSpace(accountCode);
        if (!hasCreds)
        {
            return new ProviderShipmentResult(false, null, null, null, null, carrierCode, brandName, null, null, null, null,
                "Kimlik bilgisi eksik", $"{brandName} için API kimlik bilgileri girilmeden gönderi oluşturulamaz. Kargo Ayarları ekranından API bilgilerinizi tanımlayın.");
        }

        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out _))
        {
            return new ProviderShipmentResult(false, null, null, null, null, carrierCode, brandName, null, null, null, null,
                "API adresi geçersiz", $"{brandName} için geçerli bir API adresi tanımlı değil.");
        }

        var root = baseUrl.Trim().TrimEnd('/');
        var clientRef = req.OrderId is { } oid
            ? $"GIB-{oid.ToString("N")[..12].ToUpperInvariant()}"
            : $"GIB-{Guid.NewGuid().ToString("N")[..12].ToUpperInvariant()}";

        try
        {
            using var client = httpFactory.CreateClient("CargoApi");

            if (carrierCode == "YurticiKargo")
            {
                var soap = BuildYurticiCreateSoap(accountCode, apiKey, apiSecret, req, clientRef);
                using var httpReq = new HttpRequestMessage(HttpMethod.Post, root) { Content = new StringContent(soap, Encoding.UTF8, "text/xml") };
                using var resp = await client.SendAsync(httpReq, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                var code = (int)resp.StatusCode;
                if (!resp.IsSuccessStatusCode || body.Contains("Fault", StringComparison.OrdinalIgnoreCase) || body.Contains("<outFlag>1</outFlag>", StringComparison.OrdinalIgnoreCase))
                {
                    var errDetail = ExtractXmlTag(body, "outResult") ?? ExtractXmlTag(body, "faultstring") ?? $"HTTP {code}";
                    return new ProviderShipmentResult(false, code, null, null, null, carrierCode, brandName, null, null, null, null,
                        "Yurtiçi KOPS hatası", $"Yurtiçi Kargo KOPS gönderi oluşturma hatası: {errDetail}");
                }
                var cargoKey = ShipmentReference(body, "cargoKey");
                if (cargoKey is null) throw new InvalidDataException("Taşıyıcı gönderi kimliğini doğrulamadı.");
                return new ProviderShipmentResult(true, code, cargoKey, cargoKey, cargoKey, carrierCode, brandName, null, null, null, "CREATED",
                    $"Yurtiçi Kargo KOPS SOAP üzerinden gönderi oluşturuldu (HTTP {code}).");
            }

            if (carrierCode == "ArasKargo")
            {
                var soap = BuildArasCreateSoap(accountCode, apiKey, apiSecret, req, clientRef);
                using var httpReq = new HttpRequestMessage(HttpMethod.Post, root) { Content = new StringContent(soap, Encoding.UTF8, "text/xml") };
                using var resp = await client.SendAsync(httpReq, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                var code = (int)resp.StatusCode;
                if (!resp.IsSuccessStatusCode || body.Contains("Fault", StringComparison.OrdinalIgnoreCase))
                {
                    var errDetail = ExtractXmlTag(body, "ResultMessage") ?? ExtractXmlTag(body, "faultstring") ?? $"HTTP {code}";
                    return new ProviderShipmentResult(false, code, null, null, null, carrierCode, brandName, null, null, null, null,
                        "Aras Kargo API hatası", $"Aras Kargo gönderi oluşturma hatası: {errDetail}");
                }
                var tracking = ShipmentReference(body, "TrackingNumber", "IntegrationCode");
                if (tracking is null) throw new InvalidDataException("Taşıyıcı takip numarasını doğrulamadı.");
                return new ProviderShipmentResult(true, code, tracking, tracking, tracking, carrierCode, brandName, null, null, null, "CREATED",
                    $"Aras Kargo API üzerinden gönderi oluşturuldu (HTTP {code}).");
            }

            string? token = null;
            if (carrierCode is "DhlEcommerce" or "UpsKargo" or "Navlungo" or "HepsiJet")
            {
                var (tokOk, tokStatus, tokVal) = await AcquireAccessTokenAsync(carrierCode, root, accountCode, apiKey, apiSecret, forceRefresh: false, ct);
                if (!tokOk)
                {
                    return new ProviderShipmentResult(false, tokStatus, null, null, null, carrierCode, brandName, null, null, null, null,
                        "Kimlik doğrulama hatası", $"{brandName} erişim belirteci alınamadı: {tokVal}");
                }
                token = tokVal;
            }

            using var request = BuildRestCreateRequest(carrierCode, root, accountCode, apiKey, apiSecret, token, sender, req, clientRef);
            using var restResp = await client.SendAsync(request, ct);
            var statusCode = (int)restResp.StatusCode;
            var rawBytes = await restResp.Content.ReadAsByteArrayAsync(ct);

            if (!restResp.IsSuccessStatusCode)
            {
                var errRaw = Encoding.UTF8.GetString(rawBytes);
                logger.LogWarning("{Carrier} gönderi oluşturma hatası: HTTP {Status}", carrierCode, statusCode);
                return new ProviderShipmentResult(false, statusCode, null, null, null, carrierCode, brandName, null, null, null, null,
                    "API hatası", $"{brandName} API gönderi oluşturma hatası (HTTP {statusCode}): {SummarizeError(errRaw, statusCode)}");
            }

            if (KargonomiClient.IsValidPdfBytes(rawBytes))
            {
                return new ProviderShipmentResult(true, statusCode, clientRef, clientRef, clientRef, carrierCode, brandName, null, null, rawBytes, "CREATED",
                    $"{brandName} API üzerinden resmi PDF etiketle oluşturuldu (HTTP {statusCode}).");
            }

            var rawBody = Encoding.UTF8.GetString(rawBytes).Trim();
            if (rawBody.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(rawBody);
                var r = doc.RootElement;
                var ext = TryGetDeepString(r, "id", "shipmentId", "ShipmentIdentificationNumber", "referenceId", "postNumber", "tracking_id", "cargoKey");
                var trk = TryGetDeepString(r, "trackingNumber", "TrackingNumber", "ShipmentIdentificationNumber", "trackingCode", "tracking_id", "postNumber", "ShipmentNumber", "barcode");
                var bar = TryGetDeepString(r, "barcode", "barcodeNumber", "Barcode", "trackingCode") ?? trk;
                var lblUrl = TryGetDeepString(r, "labelUrl", "pdfUrl", "barcodeUrl");

                byte[]? pdfBytes = null;
                var b64Label = TryGetDeepString(r, "GraphicImage", "barcode_pdf", "labelPdf", "pdfBase64");
                if (!string.IsNullOrWhiteSpace(b64Label))
                {
                    try
                    {
                        var decoded = Convert.FromBase64String(b64Label.Trim());
                        if (KargonomiClient.IsValidPdfBytes(decoded)) pdfBytes = decoded;
                    }
                    catch (FormatException) { }
                }

                if (string.IsNullOrWhiteSpace(ext) && string.IsNullOrWhiteSpace(trk))
                {
                    return new ProviderShipmentResult(false, statusCode, null, null, null, carrierCode, brandName, null, null, null, null,
                        "Eksik yanıt", $"{brandName} API başarılı yanıt verdi ancak takip/gönderi numarası döndürmedi.");
                }

                return new ProviderShipmentResult(true, statusCode, ext ?? trk, trk ?? ext, bar ?? trk ?? ext, carrierCode, brandName, null, lblUrl, pdfBytes, "CREATED",
                    $"{brandName} resmi API üzerinden oluşturuldu (HTTP {statusCode}).");
            }

            return new ProviderShipmentResult(false, statusCode, null, null, null, carrierCode, brandName, null, null, null, null,
                "Geçersiz yanıt", $"{brandName} API beklenmeyen içerik döndürdü (HTTP {statusCode}).");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "{Carrier} API gönderi oluşturma erişim hatası.", carrierCode);
            return new ProviderShipmentResult(false, null, null, null, null, carrierCode, brandName, null, null, null, null,
                "Ağ hatası", ex is OperationCanceledException
                    ? $"{brandName} zamanında yanıt vermedi. Gönderi taşıyıcıda oluşmuş olabilir; yeniden denemeden önce taşıyıcı panelini kontrol edin."
                    : $"{brandName} API erişim hatası: {ex.Message}");
        }
    }

    public async Task<ProviderTrackingResult> TrackShipmentAsync(
        string carrierCode,
        string? baseUrl,
        string? accountCode,
        string? apiKey,
        string? apiSecret,
        string trackingOrRef,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(trackingOrRef))
            return new ProviderTrackingResult(false, null, null, null, null, null, null, null, null, null, "Taşıyıcı API adresi veya takip numarası eksik.");

        var root = baseUrl.Trim().TrimEnd('/');
        try
        {
            using var client = httpFactory.CreateClient("CargoApi");
            HttpRequestMessage req;

            switch (carrierCode)
            {
                case "DhlEcommerce":
                {
                    var (ok, st, jwt) = await AcquireAccessTokenAsync(carrierCode, root, accountCode, apiKey, apiSecret, false, ct);
                    if (!ok) return new ProviderTrackingResult(false, st, null, null, null, null, null, null, null, null, jwt);
                    req = new HttpRequestMessage(HttpMethod.Get, $"{root}/standardqueryapi/trackshipment/{Uri.EscapeDataString(trackingOrRef)}");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
                    req.Headers.TryAddWithoutValidation("X-IBM-Client-Id", (apiKey ?? accountCode ?? "").Trim());
                    req.Headers.TryAddWithoutValidation("X-IBM-Client-Secret", (apiSecret ?? "").Trim());
                    break;
                }
                case "UpsKargo":
                {
                    var (ok, st, jwt) = await AcquireAccessTokenAsync(carrierCode, root, accountCode, apiKey, apiSecret, false, ct);
                    if (!ok) return new ProviderTrackingResult(false, st, null, null, null, null, null, null, null, null, jwt);
                    req = new HttpRequestMessage(HttpMethod.Get, $"{root}/tracking/v1/details/{Uri.EscapeDataString(trackingOrRef)}");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
                    break;
                }
                case "PttKargo":
                    req = new HttpRequestMessage(HttpMethod.Post, $"{root}/barcode-status")
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new { tracking_id = trackingOrRef }), Encoding.UTF8, "application/json"),
                    };
                    AttachPttHeaders(req, apiKey, apiSecret);
                    break;
                case "SuratKargo":
                    req = new HttpRequestMessage(HttpMethod.Post,
                        $"{root}/api/CargoTracking?UserName={Uri.EscapeDataString(apiKey ?? accountCode ?? "")}&Password={Uri.EscapeDataString(apiSecret ?? "")}&ShipmentNumber={Uri.EscapeDataString(trackingOrRef)}");
                    break;
                case "YurticiKargo":
                {
                    var esc = System.Security.SecurityElement.Escape;
                    var soap = $"""
                        <?xml version="1.0" encoding="utf-8"?>
                        <soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/" xmlns:ship="http://yurticikargo.com.tr/ShippingOrderDispatcherServices">
                          <soapenv:Body>
                            <ship:queryShipment>
                              <wsUserName>{esc(apiKey ?? accountCode ?? "")}</wsUserName>
                              <wsPassword>{esc(apiSecret ?? "")}</wsPassword>
                              <wsLanguage>TR</wsLanguage>
                              <keys>{esc(trackingOrRef)}</keys>
                              <keyType>0</keyType>
                              <addHistoricalData>true</addHistoricalData>
                              <onlyTracking>false</onlyTracking>
                            </ship:queryShipment>
                          </soapenv:Body>
                        </soapenv:Envelope>
                        """;
                    req = new HttpRequestMessage(HttpMethod.Post, root) { Content = new StringContent(soap, Encoding.UTF8, "text/xml") };
                    break;
                }
                case "Navlungo":
                {
                    var (ok, st, jwt) = await AcquireAccessTokenAsync(carrierCode, root, accountCode, apiKey, apiSecret, false, ct);
                    if (!ok) return new ProviderTrackingResult(false, st, null, null, null, null, null, null, null, null, jwt);
                    req = new HttpRequestMessage(HttpMethod.Get, $"{root}/orders/{Uri.EscapeDataString(trackingOrRef)}");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
                    break;
                }
                default:
                    req = new HttpRequestMessage(HttpMethod.Get, $"{root}/shipments/{Uri.EscapeDataString(trackingOrRef)}");
                    if (!string.IsNullOrWhiteSpace(apiKey))
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", KargonomiClient.NormalizeToken(apiKey) ?? apiKey.Trim());
                    break;
            }

            using (req)
            {
                using var resp = await client.SendAsync(req, ct);
                var code = (int)resp.StatusCode;
                var body = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                    return new ProviderTrackingResult(false, code, null, null, null, null, null, null, null, null, $"Takip sorgusu başarısız (HTTP {code}): {SummarizeError(body, code)}");

                var status = KargonomiClient.NormalizeStatus(body);
                var note = body.Length > 180 ? body[..180] : body;
                return new ProviderTrackingResult(true, code, status, status, trackingOrRef, null, null, null, null, $"Taşıyıcı API: {status} ({note})");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "{Carrier} takip sorgusu hatası.", carrierCode);
            return new ProviderTrackingResult(false, null, null, null, null, null, null, null, null, null, $"Takip bağlantı hatası: {ex.Message}");
        }
    }

    private static string? ShipmentReference(string body, params string[] keys)
    {
        var doc = System.Xml.Linq.XDocument.Parse(body);
        if (doc.Descendants().Any(e => e.Name.LocalName == "Fault"
            || (e.Name.LocalName == "outFlag" && e.Value.Trim() != "0")
            || (e.Name.LocalName == "success" && !string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))))
            return null;
        return doc.Descendants().Where(x => keys.Contains(x.Name.LocalName))
            .Select(x => x.Value.Trim()).FirstOrDefault(x => x.Length > 0);
    }

    public async Task<ProviderCancelResult> CancelShipmentAsync(
        string carrierCode,
        string? baseUrl,
        string? accountCode,
        string? apiKey,
        string? apiSecret,
        string trackingOrRef,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || (string.IsNullOrWhiteSpace(apiKey) && string.IsNullOrWhiteSpace(accountCode)))
            return new ProviderCancelResult(false, null, "Kimlik bilgisi eksik", "Taşıyıcı API kimlik bilgileri eksik olduğundan uzak iptal yapılamadı.");

        var root = baseUrl.Trim().TrimEnd('/');
        try
        {
            using var client = httpFactory.CreateClient("CargoApi");
            HttpRequestMessage req;

            switch (carrierCode)
            {
                case "SuratKargo":
                    req = new HttpRequestMessage(HttpMethod.Post,
                        $"{root}/api/CancelShipment?AccountCode={Uri.EscapeDataString(accountCode ?? apiKey ?? "")}&Password={Uri.EscapeDataString(apiSecret ?? "")}&WebOrderCode={Uri.EscapeDataString(trackingOrRef)}");
                    break;
                case "YurticiKargo":
                {
                    var esc = System.Security.SecurityElement.Escape;
                    var soap = $"""
                        <?xml version="1.0" encoding="utf-8"?>
                        <soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/" xmlns:ship="http://yurticikargo.com.tr/ShippingOrderDispatcherServices">
                          <soapenv:Body>
                            <ship:cancelShipment>
                              <wsUserName>{esc(apiKey ?? accountCode ?? "")}</wsUserName>
                              <wsPassword>{esc(apiSecret ?? "")}</wsPassword>
                              <userLanguage>TR</userLanguage>
                              <cargoKeys>{esc(trackingOrRef)}</cargoKeys>
                            </ship:cancelShipment>
                          </soapenv:Body>
                        </soapenv:Envelope>
                        """;
                    req = new HttpRequestMessage(HttpMethod.Post, root) { Content = new StringContent(soap, Encoding.UTF8, "text/xml") };
                    break;
                }
                case "UpsKargo":
                {
                    var (ok, st, jwt) = await AcquireAccessTokenAsync(carrierCode, root, accountCode, apiKey, apiSecret, false, ct);
                    if (!ok) return new ProviderCancelResult(false, st, "Token hatası", jwt);
                    req = new HttpRequestMessage(HttpMethod.Delete, $"{root}/shipments/v1/ship/cancel/{Uri.EscapeDataString(trackingOrRef)}");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
                    break;
                }
                case "Navlungo":
                {
                    var (ok, st, jwt) = await AcquireAccessTokenAsync(carrierCode, root, accountCode, apiKey, apiSecret, false, ct);
                    if (!ok) return new ProviderCancelResult(false, st, "Token hatası", jwt);
                    req = new HttpRequestMessage(HttpMethod.Post, $"{root}/orders/{Uri.EscapeDataString(trackingOrRef)}/cancel");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
                    break;
                }
                case "PttKargo":
                    req = new HttpRequestMessage(HttpMethod.Post, $"{root}/cancel-barcode")
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new { tracking_id = trackingOrRef }), Encoding.UTF8, "application/json"),
                    };
                    AttachPttHeaders(req, apiKey, apiSecret);
                    break;
                case "DhlEcommerce":
                {
                    var (ok, st, jwt) = await AcquireAccessTokenAsync(carrierCode, root, accountCode, apiKey, apiSecret, false, ct);
                    if (!ok) return new ProviderCancelResult(false, st, "Token hatası", jwt);
                    req = new HttpRequestMessage(HttpMethod.Put, $"{root}/standardcmdapi/cancelOrder/{Uri.EscapeDataString(trackingOrRef)}");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
                    req.Headers.TryAddWithoutValidation("X-IBM-Client-Id", (apiKey ?? accountCode ?? "").Trim());
                    req.Headers.TryAddWithoutValidation("X-IBM-Client-Secret", (apiSecret ?? "").Trim());
                    break;
                }
                default:
                    req = new HttpRequestMessage(HttpMethod.Post, $"{root}/shipments/{Uri.EscapeDataString(trackingOrRef)}/cancel");
                    if (!string.IsNullOrWhiteSpace(apiKey))
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", KargonomiClient.NormalizeToken(apiKey) ?? apiKey.Trim());
                    break;
            }

            using (req)
            {
                using var resp = await client.SendAsync(req, ct);
                var code = (int)resp.StatusCode;
                var raw = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                    return new ProviderCancelResult(false, code, $"İptal reddedildi (HTTP {code})", $"Taşıyıcı iptal isteği başarısız (HTTP {code}): {SummarizeError(raw, code)}");
                if (!KargonomiClient.CancellationConfirmed(code, raw))
                    return new ProviderCancelResult(false, code, "İptal doğrulanamadı.", "Taşıyıcı onayı alınamadı.");
                return new ProviderCancelResult(true, code, $"Taşıyıcı API üzerinden iptal edildi (HTTP {code}).");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "{Carrier} iptal isteği hatası.", carrierCode);
            return new ProviderCancelResult(false, null, "Bağlantı hatası", $"Taşıyıcı iptal erişim hatası: {ex.Message}");
        }
    }

    public async Task<CarrierResourcesResult> FetchResourcesAsync(
        string carrierCode,
        string brandName,
        string? baseUrl,
        string? accountCode,
        string? apiKey,
        string? apiSecret,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || (string.IsNullOrWhiteSpace(apiKey) && string.IsNullOrWhiteSpace(accountCode)))
            return new CarrierResourcesResult(false, "none", [], $"{brandName} kaynaklarını çekmek için API bilgilerini girin.");

        var root = baseUrl.Trim().TrimEnd('/');
        try
        {
            using var client = httpFactory.CreateClient("CargoApi");
            if (carrierCode == "PttKargo")
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{root}/get-warehouse");
                AttachPttHeaders(req, apiKey, apiSecret);
                using var resp = await client.SendAsync(req, ct);
                var raw = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                    return new CarrierResourcesResult(false, "warehouse", [], $"PTT depoları alınamadı (HTTP {(int)resp.StatusCode}): {SummarizeError(raw, (int)resp.StatusCode)}");

                var items = ParseGenericOptions(raw, ["warehouse_id", "id"], ["name", "warehouse_name", "title"], ["city", "address"]);
                return new CarrierResourcesResult(true, "warehouse", items, items.Count > 0 ? $"{items.Count} PTT deposu bulundu." : "PTT deposu bulunamadı.");
            }

            if (carrierCode == "Navlungo")
            {
                var (ok, st, jwt) = await AcquireAccessTokenAsync(carrierCode, root, accountCode, apiKey, apiSecret, forceRefresh: false, ct);
                if (!ok) return new CarrierResourcesResult(false, "store", [], $"Navlungo token alınamadı (HTTP {st}): {jwt}");
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{root}/stores");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
                using var resp = await client.SendAsync(req, ct);
                var raw = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                    return new CarrierResourcesResult(false, "store", [], $"Navlungo mağaza listesi alınamadı (HTTP {(int)resp.StatusCode}): {SummarizeError(raw, (int)resp.StatusCode)}");

                var items = ParseGenericOptions(raw, ["id", "storeId"], ["name", "storeName", "title"], ["city", "address"]);
                return new CarrierResourcesResult(true, "store", items, items.Count > 0 ? $"{items.Count} Navlungo mağazası bulundu." : "Navlungo mağazası bulunamadı.");
            }

            if (carrierCode == "HepsiJet")
            {
                var (ok, st, jwt) = await AcquireAccessTokenAsync(carrierCode, root, accountCode, apiKey, apiSecret, forceRefresh: false, ct);
                if (!ok) return new CarrierResourcesResult(false, "warehouse", [], $"hepsiJET token alınamadı (HTTP {st}): {jwt}");
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{root}/company/getCompanyWarehouses");
                var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{(apiKey ?? "").Trim()}:{(apiSecret ?? "").Trim()}"));
                req.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
                req.Headers.TryAddWithoutValidation("X-Auth-Token", jwt);
                using var resp = await client.SendAsync(req, ct);
                var raw = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                    return new CarrierResourcesResult(true, "warehouse", [], $"hepsiJET bağlantısı doğrulandı (depo listesi opsiyoneldir; HTTP {(int)resp.StatusCode}).");

                var items = ParseGenericOptions(raw, ["warehouseCode", "id", "code"], ["warehouseName", "name", "title"], ["city", "address"]);
                return new CarrierResourcesResult(true, "warehouse", items, items.Count > 0 ? $"{items.Count} hepsiJET deposu bulundu." : "hepsiJET bağlantısı doğrulandı.");
            }

            var (connOk, code, msg) = await TestConnectionAsync(carrierCode, brandName, root, accountCode, apiKey, apiSecret, ct);
            return new CarrierResourcesResult(connOk, "none", [], msg);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new CarrierResourcesResult(false, "none", [], $"{brandName} kaynak sorgusu hatası: {ex.Message}");
        }
    }

    private static List<CarrierResourceOption> ParseGenericOptions(string raw, string[] idKeys, string[] nameKeys, string[] detailKeys)
    {
        var list = new List<CarrierResourceOption>();
        if (string.IsNullOrWhiteSpace(raw) || !(raw.TrimStart().StartsWith('{') || raw.TrimStart().StartsWith('['))) return list;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            JsonElement arr = default;
            if (doc.RootElement.ValueKind == JsonValueKind.Array) arr = doc.RootElement;
            else if (doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array) arr = d;
            else if (doc.RootElement.TryGetProperty("warehouses", out var w) && w.ValueKind == JsonValueKind.Array) arr = w;
            else if (doc.RootElement.TryGetProperty("stores", out var s) && s.ValueKind == JsonValueKind.Array) arr = s;
            if (arr.ValueKind != JsonValueKind.Array) return list;

            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var id = TryGetDeepString(el, idKeys);
                if (string.IsNullOrWhiteSpace(id)) continue;
                var name = TryGetDeepString(el, nameKeys) ?? $"Kayıt #{id}";
                var detail = TryGetDeepString(el, detailKeys);
                list.Add(new CarrierResourceOption(id, name, detail));
            }
        }
        catch (JsonException) { }
        return list;
    }

    private async Task<(bool Ok, int? Status, string TokenOrMessage)> AcquireAccessTokenAsync(
        string carrierCode,
        string root,
        string? accountCode,
        string? apiKey,
        string? apiSecret,
        bool forceRefresh,
        CancellationToken ct)
    {
        // Belirteç yalnız aynı adres ve aynı kimlik bilgisi için paylaşılır; parolası yanlış olan firma başkasının belirtecini kullanamaz.
        var cacheKey = Hashing.Sha256Hex(Encoding.UTF8.GetBytes(string.Join('\n', carrierCode, root, accountCode, apiKey, apiSecret)));
        if (!forceRefresh && _tokenCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2))
            return (true, 200, cached.Token);

        using var client = httpFactory.CreateClient("CargoApi");
        HttpRequestMessage req;

        switch (carrierCode)
        {
            case "DhlEcommerce":
                req = new HttpRequestMessage(HttpMethod.Post, $"{root}/token")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        customerNumber = accountCode ?? apiKey ?? "",
                        password = apiSecret ?? "",
                        identityType = 1,
                    }), Encoding.UTF8, "application/json"),
                };
                req.Headers.TryAddWithoutValidation("X-IBM-Client-Id", (apiKey ?? accountCode ?? "").Trim());
                req.Headers.TryAddWithoutValidation("X-IBM-Client-Secret", (apiSecret ?? "").Trim());
                break;

            case "UpsKargo":
            {
                var oauthBase = root.Contains("cie.ups.com", StringComparison.OrdinalIgnoreCase)
                    ? "https://wwwcie.ups.com"
                    : "https://onlinetools.ups.com";
                req = new HttpRequestMessage(HttpMethod.Post, $"{oauthBase}/security/v1/oauth/token")
                {
                    Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("grant_type", "client_credentials")]),
                };
                var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{(apiKey ?? "").Trim()}:{(apiSecret ?? "").Trim()}"));
                req.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
                if (!string.IsNullOrWhiteSpace(accountCode))
                    req.Headers.TryAddWithoutValidation("x-merchant-id", accountCode.Trim());
                break;
            }

            case "Navlungo":
            {
                var idBase = root.Contains("-qa", StringComparison.OrdinalIgnoreCase)
                    ? "https://identity-qa.navlungo.com"
                    : "https://identity.navlungo.com";
                req = new HttpRequestMessage(HttpMethod.Post, $"{idBase}/connect/token")
                {
                    Content = new FormUrlEncodedContent(
                    [
                        new KeyValuePair<string, string>("grant_type", "client_credentials"),
                        new KeyValuePair<string, string>("client_id", (apiKey ?? "").Trim()),
                        new KeyValuePair<string, string>("client_secret", (apiSecret ?? "").Trim()),
                    ]),
                };
                break;
            }

            case "HepsiJet":
            {
                req = new HttpRequestMessage(HttpMethod.Get, $"{root}/auth/getToken");
                var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{(apiKey ?? "").Trim()}:{(apiSecret ?? "").Trim()}"));
                req.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
                break;
            }

            default:
                return (false, null, "Token akışı desteklenmiyor.");
        }

        using (req)
        {
            using var resp = await client.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                return (false, (int)resp.StatusCode, $"HTTP {(int)resp.StatusCode}: {SummarizeError(body, (int)resp.StatusCode)}");

            using var doc = JsonDocument.Parse(body);
            var token = TryGetDeepString(doc.RootElement, "access_token", "jwt", "token") ?? "";
            if (string.IsNullOrWhiteSpace(token))
                return (false, (int)resp.StatusCode, "Token yanıtı boş döndü.");

            _tokenCache[cacheKey] = (token, DateTimeOffset.UtcNow.AddMinutes(50));
            return (true, (int)resp.StatusCode, token);
        }
    }

    private static HttpRequestMessage BuildRestCreateRequest(
        string carrierCode,
        string root,
        string? accountCode,
        string? apiKey,
        string? apiSecret,
        string? token,
        CargoSenderInfo sender,
        CreateCargoShipmentRequest req,
        string refNo)
    {
        switch (carrierCode)
        {
            case "DhlEcommerce":
            {
                var r = new HttpRequestMessage(HttpMethod.Post, $"{root}/standardcmdapi/createOrder")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        order = new
                        {
                            referenceId = refNo,
                            barcode = refNo,
                            isCOD = 0,
                            codAmount = 0,
                            shipmentServiceType = 1,
                            packagingType = 1,
                            content = req.ContentDescription ?? "Ticari Gönderi",
                            paymentType = 1,
                            deliveryType = 1,
                        },
                        orderPieceList = Enumerable.Range(1, Math.Max(1, req.PackageCount)).Select(idx => new
                        {
                            barcode = $"{refNo}_{idx}",
                            desi = Math.Max(1, (int)Math.Ceiling(req.Desi / Math.Max(1, req.PackageCount))),
                            kg = Math.Max(1, (int)Math.Ceiling(req.WeightKg / Math.Max(1, req.PackageCount))),
                            content = "Paket",
                        }),
                        recipient = new
                        {
                            fullName = req.ReceiverName,
                            cityName = req.ReceiverCity,
                            districtName = req.ReceiverDistrict ?? req.ReceiverCity,
                            address = req.ReceiverAddress,
                            mobilePhoneNumber = req.ReceiverPhone ?? "",
                        },
                    }), Encoding.UTF8, "application/json"),
                };
                if (token is not null) r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                r.Headers.TryAddWithoutValidation("X-IBM-Client-Id", (apiKey ?? accountCode ?? "").Trim());
                r.Headers.TryAddWithoutValidation("X-IBM-Client-Secret", (apiSecret ?? "").Trim());
                return r;
            }

            case "HepsiJet":
            {
                var r = new HttpRequestMessage(HttpMethod.Post, $"{root}/advance/sendDeliveryAdvance/v2")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        company = new { name = accountCode ?? sender.Name },
                        delivery = new
                        {
                            customerDeliveryNo = refNo,
                            totalParcels = Math.Max(1, req.PackageCount),
                            desi = req.Desi,
                            receiver = new
                            {
                                firstName = req.ReceiverName,
                                lastName = "-",
                                phone1 = req.ReceiverPhone ?? "",
                                address = new { city = new { name = req.ReceiverCity }, town = new { name = req.ReceiverDistrict ?? req.ReceiverCity }, addressLine1 = req.ReceiverAddress },
                            },
                        },
                    }), Encoding.UTF8, "application/json"),
                };
                var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{(apiKey ?? "").Trim()}:{(apiSecret ?? "").Trim()}"));
                r.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
                if (token is not null) r.Headers.TryAddWithoutValidation("X-Auth-Token", token);
                return r;
            }

            case "PttKargo":
            {
                var r = new HttpRequestMessage(HttpMethod.Post, $"{root}/create-barcode")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        orders = new[]
                        {
                            new
                            {
                                order_id = refNo,
                                warehouse_id = long.TryParse(accountCode, NumberStyles.Integer, CultureInfo.InvariantCulture, out var wh) ? wh : 1,
                            },
                        },
                    }), Encoding.UTF8, "application/json"),
                };
                AttachPttHeaders(r, apiKey, apiSecret);
                return r;
            }

            case "SuratKargo":
            {
                return new HttpRequestMessage(HttpMethod.Post, $"{root}/api/CreateShipment")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        AliciUnvan = req.ReceiverName,
                        AliciIl = req.ReceiverCity,
                        AliciIlce = req.ReceiverDistrict ?? req.ReceiverCity,
                        AliciAdres = req.ReceiverAddress,
                        AliciTelefon = req.ReceiverPhone ?? "",
                        ReferansNo = refNo,
                        SiparisKodu = refNo,
                        OdemeTipi = 1,
                        TeslimSekli = 1,
                        KargoIcerigi = req.ContentDescription ?? "Ticari Ürün",
                    }), Encoding.UTF8, "application/json"),
                };
            }

            case "UpsKargo":
            {
                var r = new HttpRequestMessage(HttpMethod.Post, $"{root}/shipments/v1/ship")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        ShipmentRequest = new
                        {
                            Request = new { SubVersion = "1801", TransactionReference = new { CustomerContext = refNo } },
                            Shipment = new
                            {
                                Description = req.ContentDescription ?? "E-Ticaret Gönderisi",
                                Shipper = new
                                {
                                    Name = sender.Name,
                                    ShipperNumber = accountCode ?? "",
                                    Address = new { AddressLine = new[] { sender.Address }, City = sender.City, CountryCode = "TR" },
                                },
                                ShipTo = new
                                {
                                    Name = req.ReceiverName,
                                    Phone = new { Number = req.ReceiverPhone ?? "" },
                                    Address = new { AddressLine = new[] { req.ReceiverAddress }, City = req.ReceiverCity, CountryCode = "TR" },
                                },
                                Package = Enumerable.Range(0, Math.Max(1, req.PackageCount)).Select(i => new
                                {
                                    Packaging = new { Code = "02" },
                                    PackageWeight = new
                                    {
                                        UnitOfMeasurement = new { Code = "KGS" },
                                        Weight = (req.Packages is { Count: > 0 } packages ? packages[i].WeightKg :
                                            decimal.Round(req.WeightKg * (i + 1) / req.PackageCount, 3) -
                                            decimal.Round(req.WeightKg * i / req.PackageCount, 3)).ToString("0.###", CultureInfo.InvariantCulture)
                                    }
                                }).ToArray(),
                            },
                            LabelSpecification = new { LabelImageFormat = new { Code = "PDF" } },
                        },
                    }), Encoding.UTF8, "application/json"),
                };
                if (token is not null) r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                r.Headers.TryAddWithoutValidation("transId", refNo);
                r.Headers.TryAddWithoutValidation("transactionSource", "GIBFramework");
                return r;
            }

            default:
            {
                var r = new HttpRequestMessage(HttpMethod.Post, carrierCode == "KolayGelsin" ? $"{root}/Shipment/SaveShipment" : $"{root}/orders")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        reference_id = refNo,
                        accountCode,
                        senderName = sender.Name,
                        senderCity = sender.City,
                        senderAddress = sender.Address,
                        receiverName = req.ReceiverName,
                        receiverPhone = req.ReceiverPhone ?? "",
                        receiverCity = req.ReceiverCity,
                        receiverDistrict = req.ReceiverDistrict ?? req.ReceiverCity,
                        receiverAddress = req.ReceiverAddress,
                        weight = Math.Max(0.5m, req.WeightKg),
                        desi = Math.Max(0.5m, req.Desi),
                        pieceCount = Math.Max(1, req.PackageCount),
                    }), Encoding.UTF8, "application/json"),
                };
                if (token is not null) r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                else if (!string.IsNullOrWhiteSpace(apiKey)) r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", KargonomiClient.NormalizeToken(apiKey) ?? apiKey.Trim());
                r.Headers.TryAddWithoutValidation("X-localization", "tr");
                return r;
            }
        }
    }

    private static void AttachPttHeaders(HttpRequestMessage req, string? apiKey, string? apiSecret)
    {
        if (!string.IsNullOrWhiteSpace(apiKey)) req.Headers.TryAddWithoutValidation("Api-Key", apiKey.Trim());
        if (!string.IsNullOrWhiteSpace(apiSecret)) req.Headers.TryAddWithoutValidation("Access-Token", apiSecret.Trim());
        req.Headers.TryAddWithoutValidation("X-Correlation-Id", Guid.NewGuid().ToString("D"));
    }

    private static string BuildYurticiCreateSoap(string? account, string? user, string? pass, CreateCargoShipmentRequest req, string refNo)
    {
        var esc = System.Security.SecurityElement.Escape;
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/" xmlns:ship="http://yurticikargo.com.tr/ShippingOrderDispatcherServices">
              <soapenv:Body>
                <ship:createShipment>
                  <wsUserName>{esc(user ?? account ?? string.Empty)}</wsUserName>
                  <wsPassword>{esc(pass ?? string.Empty)}</wsPassword>
                  <userLanguage>TR</userLanguage>
                  <ShippingOrderVO>
                    <cargoKey>{esc(refNo)}</cargoKey>
                    <invoiceKey>{esc(refNo)}</invoiceKey>
                    <receiverCustName>{esc(req.ReceiverName)}</receiverCustName>
                    <receiverAddress>{esc($"{req.ReceiverAddress} {req.ReceiverDistrict} {req.ReceiverCity}".Trim())}</receiverAddress>
                    <receiverPhone1>{esc(req.ReceiverPhone ?? string.Empty)}</receiverPhone1>
                    <cargoCount>{Math.Max(1, req.PackageCount)}</cargoCount>
                    <desi>{Math.Max(1, (int)Math.Ceiling(req.Desi))}</desi>
                    <kg>{Math.Max(1, (int)Math.Ceiling(req.WeightKg))}</kg>
                  </ShippingOrderVO>
                </ship:createShipment>
              </soapenv:Body>
            </soapenv:Envelope>
            """;
    }

    private static string BuildArasCreateSoap(string? account, string? user, string? pass, CreateCargoShipmentRequest req, string refNo)
    {
        var esc = System.Security.SecurityElement.Escape;
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/">
              <soapenv:Body>
                <SetOrder>
                  <UserName>{esc(user ?? account ?? string.Empty)}</UserName>
                  <Password>{esc(pass ?? string.Empty)}</Password>
                  <IntegrationCode>{esc(refNo)}</IntegrationCode>
                  <ReceiverName>{esc(req.ReceiverName)}</ReceiverName>
                  <ReceiverAddress>{esc(req.ReceiverAddress)}</ReceiverAddress>
                  <ReceiverCityName>{esc(req.ReceiverCity)}</ReceiverCityName>
                  <ReceiverTownName>{esc(req.ReceiverDistrict ?? req.ReceiverCity)}</ReceiverTownName>
                  <ReceiverPhone1>{esc(req.ReceiverPhone ?? string.Empty)}</ReceiverPhone1>
                  <PieceCount>{Math.Max(1, req.PackageCount)}</PieceCount>
                </SetOrder>
              </soapenv:Body>
            </soapenv:Envelope>
            """;
    }

    private static string? ExtractXmlTag(string xml, string tagName)
    {
        var open = $"<{tagName}>";
        var close = $"</{tagName}>";
        var i = xml.IndexOf(open, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        var j = xml.IndexOf(close, i + open.Length, StringComparison.OrdinalIgnoreCase);
        if (j < 0) return null;
        var val = xml[(i + open.Length)..j].Trim();
        return string.IsNullOrWhiteSpace(val) ? null : val;
    }

    private static string SummarizeError(string raw, int status)
    {
        if (string.IsNullOrWhiteSpace(raw)) return $"HTTP {status}";
        var t = raw.Trim();
        if (t.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(t);
                var msg = TryGetDeepString(doc.RootElement, "message", "error", "error_description", "detail", "title");
                if (!string.IsNullOrWhiteSpace(msg)) return msg;
            }
            catch (JsonException) { }
        }
        return t.Length > 200 ? t[..200] + "…" : t;
    }

    private static string? TryGetDeepString(JsonElement el, params string[] names)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var n in names)
        {
            if (el.TryGetProperty(n, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            {
                var s = v.ToString();
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
        }
        foreach (var prop in el.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Object)
            {
                var nested = TryGetDeepString(prop.Value, names);
                if (nested is not null) return nested;
            }
        }
        return null;
    }
}
