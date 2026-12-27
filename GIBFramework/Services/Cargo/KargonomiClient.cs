using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace GIBFramework.Services.Cargo;

public sealed class KargonomiClient(IHttpClientFactory httpFactory, CargoCatalogStore catalog, ILogger<KargonomiClient> logger)
{
    private const int MaxPdfBytes = 15 * 1024 * 1024;
    private static readonly byte[] PdfMagic = "%PDF-"u8.ToArray();

    private readonly ConcurrentDictionary<string, (IReadOnlyList<KargonomiLocationItem> Items, DateTimeOffset ExpiresAt)> _statesCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (IReadOnlyList<KargonomiLocationItem> Items, DateTimeOffset ExpiresAt)> _citiesCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (long? WarehouseId, DateTimeOffset ExpiresAt)> _warehouseCache = new(StringComparer.OrdinalIgnoreCase);

    public static string? NormalizeToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[7..].Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    public static string? NormalizeTurkishPhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var digits = new string([.. raw.Where(char.IsDigit)]);
        if (digits.StartsWith("0090", StringComparison.Ordinal) && digits.Length == 14) digits = digits[4..];
        else if (digits.StartsWith("90", StringComparison.Ordinal) && digits.Length == 12) digits = digits[2..];
        else if (digits.StartsWith('0') && digits.Length == 11) digits = digits[1..];
        return digits.Length == 10 ? digits : null;
    }

    public async Task<(bool Connected, int? HttpStatus, string Message)> TestConnectionAsync(string? bearerToken, string? baseUrl, CancellationToken ct)
    {
        var token = NormalizeToken(bearerToken);
        if (token is null)
            return (false, null, "Kargonomi API anahtarı (Bearer Token) girilmemiş.");

        var root = ResolveRoot(baseUrl);
        try
        {
            using var req = CreateJsonRequest(HttpMethod.Get, $"{root}/user/credit", token);
            using var client = httpFactory.CreateClient("CargoApi");
            using var resp = await client.SendAsync(req, ct);
            var code = (int)resp.StatusCode;
            var raw = await resp.Content.ReadAsStringAsync(ct);

            if (!resp.IsSuccessStatusCode)
            {
                var detail = ExtractApiError(raw, code);
                return (false, code, $"Kargonomi API kimlik doğrulaması başarısız (HTTP {code}): {detail}");
            }

            var creditSummary = ExtractCreditSummary(raw);
            return (true, code, string.IsNullOrEmpty(creditSummary)
                ? $"Kargonomi API bağlantısı doğrulandı (HTTP {code})."
                : $"Kargonomi API bağlantısı doğrulandı (HTTP {code}). {creditSummary}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Kargonomi bağlantı testi ağ/erişim hatası.");
            return (false, null, $"Kargonomi API erişim hatası: {ex.Message}");
        }
    }

    public async Task<IReadOnlyList<KargonomiLocationItem>> GetStatesAsync(string token, string root, CancellationToken ct)
    {
        if (_statesCache.TryGetValue(root, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow)
            return cached.Items;

        using var client = httpFactory.CreateClient("CargoApi");
        using var req = CreateJsonRequest(HttpMethod.Get, $"{root}/states", token);
        using var resp = await client.SendAsync(req, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new ProviderUnavailableException($"Kargonomi il listesi (/states) alınamadı (HTTP {(int)resp.StatusCode}): {ExtractApiError(raw, (int)resp.StatusCode)}");
        }

        var items = ParseLocations(raw);
        if (items.Count > 0)
            _statesCache[root] = (items, DateTimeOffset.UtcNow.AddHours(6));
        return items;
    }

    public async Task<IReadOnlyList<KargonomiLocationItem>> GetCitiesAsync(string token, string root, int stateId, CancellationToken ct)
    {
        var key = $"{root}:{stateId}";
        if (_citiesCache.TryGetValue(key, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow)
            return cached.Items;

        using var client = httpFactory.CreateClient("CargoApi");
        using var req = CreateJsonRequest(HttpMethod.Get, $"{root}/cities/{stateId}", token);
        using var resp = await client.SendAsync(req, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new ProviderUnavailableException($"Kargonomi ilçe listesi (/cities/{stateId}) alınamadı (HTTP {(int)resp.StatusCode}): {ExtractApiError(raw, (int)resp.StatusCode)}");
        }

        var items = ParseLocations(raw);
        if (items.Count > 0)
            _citiesCache[key] = (items, DateTimeOffset.UtcNow.AddHours(6));
        return items;
    }

    public async Task<(int StateId, int CityId)> ResolveLocationIdsAsync(string token, string root, string cityName, string? districtName, CancellationToken ct)
    {
        var states = await GetStatesAsync(token, root, ct);
        var targetState = CargoCatalog.NormalizeToken(cityName);
        var matchedState = states.FirstOrDefault(s => CargoCatalog.NormalizeToken(s.Name) == targetState)
            ?? states.FirstOrDefault(s => CargoCatalog.NormalizeToken(s.Name).Contains(targetState, StringComparison.Ordinal) || targetState.Contains(CargoCatalog.NormalizeToken(s.Name), StringComparison.Ordinal));

        if (matchedState is null)
        {
            throw new ValidationFailedException("KARGONOMI_INVALID_STATE", $"Kargonomi API üzerinde '{cityName}' ili eşleştirilemedi.", [$"Geçersiz il adı: {cityName}"]);
        }

        var cities = await GetCitiesAsync(token, root, matchedState.Id, ct);
        if (cities.Count == 0)
        {
            throw new ProviderUnavailableException($"Kargonomi API '{matchedState.Name}' ili için ilçe listesi döndürmedi.");
        }

        if (!string.IsNullOrWhiteSpace(districtName))
        {
            var targetDist = CargoCatalog.NormalizeToken(districtName);
            var matchedDist = cities.FirstOrDefault(c => CargoCatalog.NormalizeToken(c.Name) == targetDist)
                ?? cities.FirstOrDefault(c => CargoCatalog.NormalizeToken(c.Name).Contains(targetDist, StringComparison.Ordinal) || targetDist.Contains(CargoCatalog.NormalizeToken(c.Name), StringComparison.Ordinal));
            if (matchedDist is not null)
                return (matchedState.Id, matchedDist.Id);
        }

        var merkez = cities.FirstOrDefault(c => CargoCatalog.NormalizeToken(c.Name) is "merkez" or "fatih" or "cankaya" or "konak");
        return (matchedState.Id, (merkez ?? cities[0]).Id);
    }

    public async Task<(long ShipmentId, string? RawStatus)> CreateOrUpdateDraftAsync(
        string bearerToken,
        string? baseUrl,
        long? warehouseId,
        CargoSenderInfo sender,
        CreateCargoShipmentRequest req,
        CancellationToken ct)
    {
        var token = NormalizeToken(bearerToken)
            ?? throw new ValidationFailedException("KARGONOMI_TOKEN_MISSING", "Kargonomi API anahtarı yapılandırılmamış.", []);

        var buyerName = req.ReceiverName.Trim();
        if (buyerName.Length < 5)
            throw new ValidationFailedException("KARGONOMI_BUYER_NAME", "Kargonomi için alıcı adı en az 5 karakter olmalıdır.", []);

        var buyerPhone = NormalizeTurkishPhone(req.ReceiverPhone);
        if (buyerPhone is null)
            throw new ValidationFailedException("KARGONOMI_BUYER_PHONE", "Kargonomi için alıcı telefonu geçerli 10 haneli Türkiye numarası olmalıdır (örn. 5xx xxx xx xx).", []);

        var buyerAddress = req.ReceiverAddress.Trim();
        if (buyerAddress.Length < 10)
            buyerAddress = $"{buyerAddress} {req.ReceiverDistrict} {req.ReceiverCity}".Trim();
        if (buyerAddress.Length < 10)
            throw new ValidationFailedException("KARGONOMI_BUYER_ADDRESS", "Kargonomi için alıcı açık adresi en az 10 karakter olmalıdır.", []);

        var root = ResolveRoot(baseUrl);
        var (buyerStateId, buyerCityId) = await ResolveLocationIdsAsync(token, root, req.ReceiverCity, req.ReceiverDistrict, ct);

        var shipmentBody = new Dictionary<string, object?>
        {
            ["buyer_name"] = buyerName,
            ["buyer_email"] = string.IsNullOrWhiteSpace(req.ReceiverEmail) ? "bildirim@musteri.local" : req.ReceiverEmail.Trim(),
            ["buyer_phone"] = buyerPhone,
            ["buyer_address"] = buyerAddress.Length > 512 ? buyerAddress[..512] : buyerAddress,
            ["buyer_state_id"] = buyerStateId,
            ["buyer_city_id"] = buyerCityId,
        };

        var buyerPhone2 = NormalizeTurkishPhone(req.ReceiverPhone2);
        if (buyerPhone2 is not null)
            shipmentBody["buyer_phone_2"] = buyerPhone2;

        var buyerTaxDigits = new string([.. (req.ReceiverTaxId ?? string.Empty).Where(char.IsDigit)]);
        if (buyerTaxDigits.Length == 11 && Models.Taxpayers.TaxIdentifier.TryParse(buyerTaxDigits, out _, out _))
        {
            shipmentBody["buyer_tax_number"] = buyerTaxDigits;
            var buyerTaxPlace = NormalizeTaxPlace(req.ReceiverTaxOffice);
            if (!string.IsNullOrWhiteSpace(buyerTaxPlace))
                shipmentBody["buyer_tax_place"] = buyerTaxPlace;
        }

        var effectiveWarehouseId = warehouseId is > 0
            ? warehouseId
            : await TryResolveDefaultWarehouseIdAsync(token, root, ct);

        if (effectiveWarehouseId is > 0)
        {
            shipmentBody["warehouse_id"] = effectiveWarehouseId.Value;
        }
        else
        {
            var senderPhone = NormalizeTurkishPhone(sender.Phone) ?? "5000000000";
            var senderAddr = string.IsNullOrWhiteSpace(sender.Address) || sender.Address.Trim().Length < 10
                ? $"{sender.Address} {sender.District} {sender.City} Merkez".Trim()
                : sender.Address.Trim();
            var (senderStateId, senderCityId) = await ResolveLocationIdsAsync(token, root,
                string.IsNullOrWhiteSpace(sender.City) ? "İstanbul" : sender.City,
                sender.District, ct);

            var cleanSenderName = sender.Name.Trim();
            if (cleanSenderName.Length < 5 || !cleanSenderName.Contains(' ', StringComparison.Ordinal))
                cleanSenderName = $"{cleanSenderName} Firma".Trim();

            shipmentBody["sender_name"] = cleanSenderName.Length > 255 ? cleanSenderName[..255] : cleanSenderName;
            shipmentBody["sender_email"] = string.IsNullOrWhiteSpace(sender.Email) ? "sevkiyat@firma.local" : sender.Email.Trim();
            shipmentBody["sender_phone"] = senderPhone;
            shipmentBody["sender_address"] = senderAddr.Length > 512 ? senderAddr[..512] : senderAddr;
            shipmentBody["sender_state_id"] = senderStateId;
            shipmentBody["sender_city_id"] = senderCityId;

            var cleanTaxDigits = new string([.. (sender.TaxId ?? string.Empty).Where(char.IsDigit)]);
            if (cleanTaxDigits.Length == 11 && Models.Taxpayers.TaxIdentifier.TryParse(cleanTaxDigits, out _, out _))
            {
                shipmentBody["sender_tax_number"] = cleanTaxDigits;
                var cleanTaxOffice = NormalizeTaxPlace(sender.TaxOffice);
                if (!string.IsNullOrWhiteSpace(cleanTaxOffice))
                    shipmentBody["sender_tax_place"] = cleanTaxOffice;
            }
        }

        if (req.Packages is { Count: > 0 })
        {
            shipmentBody["packages"] = req.Packages.Select((p, idx) => new
            {
                content = string.IsNullOrWhiteSpace(p.Content) ? $"Koli {idx + 1}" : p.Content.Trim(),
                barcode = string.IsNullOrWhiteSpace(p.ReferenceNo) ? string.Empty : p.ReferenceNo.Trim(),
                desi = Math.Max(0.5m, Math.Max(p.Desi, p.WeightKg)).ToString("0.##", CultureInfo.InvariantCulture),
            }).ToArray();
        }
        else
        {
            var pkgCount = Math.Max(1, req.PackageCount);
            var perPkgDesi = Math.Max(0.5m, decimal.Round(Math.Max(req.Desi, req.WeightKg) / pkgCount, 2, MidpointRounding.AwayFromZero));
            var contentDesc = !string.IsNullOrWhiteSpace(req.ContentDescription)
                ? req.ContentDescription.Trim()
                : req.OrderId is { } oid ? $"Sipariş {oid.ToString("N")[..10]}" : "Ticari Ürün";

            shipmentBody["packages"] = Enumerable.Range(0, pkgCount).Select(_ => new
            {
                content = contentDesc,
                barcode = string.Empty,
                desi = perPkgDesi.ToString("0.##", CultureInfo.InvariantCulture),
            }).ToArray();
        }

        var bodyJson = JsonSerializer.Serialize(new { shipment = shipmentBody });
        var hasExisting = long.TryParse(req.ExistingExternalShipmentId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var existingId) && existingId > 0;
        var method = hasExisting ? HttpMethod.Put : HttpMethod.Post;
        var url = hasExisting ? $"{root}/shipments/{existingId}" : $"{root}/shipments";
        var idemKey = $"gib-{Guid.NewGuid():N}";

        using var resp = await SendWithRetryAsync(
            () =>
            {
                var r = CreateJsonRequest(method, url, token);
                r.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
                if (!hasExisting) r.Headers.TryAddWithoutValidation("Idempotency-Key", idemKey);
                return r;
            },
            ct);

        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            var errMsg = ExtractApiError(raw, (int)resp.StatusCode);
            logger.LogWarning("Kargonomi taslak gönderi oluşturma/güncelleme başarısız: HTTP {Status} - {Err}", (int)resp.StatusCode, errMsg);
            throw new ProviderUnavailableException($"Kargonomi gönderi taslağı oluşturulamadı (HTTP {(int)resp.StatusCode}): {errMsg}");
        }

        using var doc = JsonDocument.Parse(raw);
        var shipmentEl = doc.RootElement.TryGetProperty("shipment", out var sEl) ? sEl
            : doc.RootElement.TryGetProperty("data", out var dEl) ? dEl
            : doc.RootElement;
        var idStr = shipmentEl.TryGetProperty("id", out var idEl) ? idEl.ToString() : null;
        if (!long.TryParse(idStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId) || numericId <= 0)
        {
            throw new ProviderUnavailableException("Kargonomi API geçerli bir gönderi kimliği (shipment.id) döndürmedi.");
        }

        var rawStatus = TryReadString(shipmentEl, "status_label", "status");
        return (numericId, rawStatus);
    }

    public async Task<CargoQuoteComparisonResult> ComparePricesAsync(
        string bearerToken,
        string? baseUrl,
        long shipmentId,
        CancellationToken ct,
        bool pricesIncludeVat = true,
        decimal vatRate = 20m)
    {
        var token = NormalizeToken(bearerToken);
        var now = DateTimeOffset.UtcNow;
        if (token is null)
        {
            return new CargoQuoteComparisonResult(false, true, null, [], now, "Kargonomi API anahtarı girilmeden canlı fiyat karşılaştırması yapılamaz.");
        }

        var root = ResolveRoot(baseUrl);
        using var client = httpFactory.CreateClient("CargoApi");
        using var req = CreateJsonRequest(HttpMethod.Get, $"{root}/shipment-price-comparison/{shipmentId}", token);
        using var resp = await client.SendAsync(req, ct);
        var code = (int)resp.StatusCode;
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            return new CargoQuoteComparisonResult(false, false, shipmentId.ToString(CultureInfo.InvariantCulture), [], now,
                $"Kargonomi fiyat karşılaştırması başarısız (HTTP {code}): {ExtractApiError(raw, code)}", code);
        }

        using var doc = JsonDocument.Parse(raw);
        if (!doc.RootElement.TryGetProperty("shipping_provider_with_price", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return new CargoQuoteComparisonResult(false, false, shipmentId.ToString(CultureInfo.InvariantCulture), [], now,
                "Kargonomi API fiyat karşılaştırma listesi (shipping_provider_with_price) döndürmedi.", code);
        }

        var list = new List<CargoQuote>();
        foreach (var p in arr.EnumerateArray())
        {
            var pid = p.TryGetProperty("id", out var idEl) ? idEl.ToString() : string.Empty;
            if (pid == "-1") continue;

            var name = TryReadString(p, "name") ?? string.Empty;
            var slug = TryReadString(p, "slug") ?? pid;

            if (await catalog.IsExcludedCarrierAsync(name, ct) || await catalog.IsExcludedCarrierAsync(slug, ct))
                continue;

            var mappedCode = await catalog.MapSlugToCarrierCodeAsync(string.IsNullOrWhiteSpace(slug) ? name : slug, pid, ct);
            var priceEl = p.TryGetProperty("price", out var prEl) ? prEl : default;
            var priceText = priceEl.ValueKind switch
            {
                JsonValueKind.String => priceEl.GetString() ?? string.Empty,
                JsonValueKind.Number => priceEl.GetRawText(),
                _ => string.Empty,
            };

            var (exclVat, inclVat, available, unavailableReason) = ParseKargonomiPrice(priceText, pricesIncludeVat, vatRate);
            list.Add(new CargoQuote(
                mappedCode,
                string.IsNullOrWhiteSpace(name) ? mappedCode : name.Trim(),
                available
                    ? (pricesIncludeVat ? "Kargonomi Canlı Tarife (API KDV Dahil)" : $"Kargonomi Canlı Tarife (+%{vatRate:0} KDV Eklendi)")
                    : (unavailableReason ?? "Hizmet Dışı"),
                inclVat,
                "TRY",
                null,
                pid,
                Cheapest: false,
                PriceExclVat: exclVat,
                VatRate: vatRate,
                Available: available,
                UnavailableReason: unavailableReason,
                QuotedAt: now,
                Source: "KargonomiLive"));
        }

        var availablePrices = list.Where(q => q.Available && q.PriceInclVat is > 0).ToList();
        decimal? minPrice = availablePrices.Count > 0 ? availablePrices.Min(q => q.PriceInclVat!.Value) : null;

        var ordered = list
            .Select(q => q with { Cheapest = minPrice is { } m && q.Available && q.PriceInclVat == m })
            .OrderByDescending(q => q.Available)
            .ThenBy(q => q.PriceInclVat ?? decimal.MaxValue)
            .ToList();

        return new CargoQuoteComparisonResult(
            true,
            false,
            shipmentId.ToString(CultureInfo.InvariantCulture),
            ordered,
            now,
            availablePrices.Count > 0
                ? $"{availablePrices.Count} taşıyıcı için canlı Kargonomi teklifi alındı."
                : "Bu rota ve paket için uygun aktif taşıyıcı teklifi bulunamadı.",
            code);
    }

    public async Task<ProviderShipmentResult> ConfirmShippingPriceAsync(
        string bearerToken,
        string? baseUrl,
        long shipmentId,
        string? providerIdOrCarrierCode,
        bool selectCheapest,
        CancellationToken ct)
    {
        var token = NormalizeToken(bearerToken);
        if (token is null)
            return new ProviderShipmentResult(false, null, null, null, null, null, null, null, null, null, null, "Token eksik", "Kargonomi API anahtarı yapılandırılmamış.");

        var root = ResolveRoot(baseUrl);
        int providerId = -1;
        if (!selectCheapest && !string.IsNullOrWhiteSpace(providerIdOrCarrierCode))
        {
            if (int.TryParse(providerIdOrCarrierCode.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedId) && parsedId > 0)
                providerId = parsedId;
            else if (await catalog.ResolveKargonomiProviderIdAsync(providerIdOrCarrierCode, ct) is { } mapped)
                providerId = mapped;
        }

        using var client = httpFactory.CreateClient("CargoApi");
        using var form = new MultipartFormDataContent
        {
            { new StringContent(shipmentId.ToString(CultureInfo.InvariantCulture)), "shipment_id" },
            { new StringContent(providerId.ToString(CultureInfo.InvariantCulture)), "shipping_provider_id" },
        };
        using var confirmReq = new HttpRequestMessage(HttpMethod.Post, $"{root}/confirm-shipping-price") { Content = form };
        confirmReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        confirmReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var confirmResp = await client.SendAsync(confirmReq, ct);
        var confirmCode = (int)confirmResp.StatusCode;
        var confirmRaw = await confirmResp.Content.ReadAsStringAsync(ct);
        if (!confirmResp.IsSuccessStatusCode)
        {
            var err = ExtractApiError(confirmRaw, confirmCode);
            return new ProviderShipmentResult(false, confirmCode, shipmentId.ToString(CultureInfo.InvariantCulture),
                null, null, null, null, null, null, null, null, "Fiyat onayı başarısız",
                $"Kargonomi fiyat onayı başarısız (HTTP {confirmCode}): {err}");
        }

        var extId = shipmentId.ToString(CultureInfo.InvariantCulture);
        var details = await GetShipmentAsync(token, root, extId, ct);
        var label = await GetBarcodePdfAsync(token, root, shipmentId, ct);

        for (var attempt = 0; attempt < 2 && (string.IsNullOrWhiteSpace(details.TrackingNumber) || !label.Succeeded); attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1200), ct);
            if (string.IsNullOrWhiteSpace(details.TrackingNumber))
            {
                var nextDetails = await GetShipmentAsync(token, root, extId, ct);
                if (nextDetails.Succeeded) details = nextDetails;
            }
            if (!label.Succeeded)
            {
                var nextLabel = await GetBarcodePdfAsync(token, root, shipmentId, ct);
                if (nextLabel.Succeeded) label = nextLabel;
            }
        }

        var carrierName = details.CarrierName ?? "Kargonomi";
        var carrierCode = await catalog.MapSlugToCarrierCodeAsync(carrierName, providerId.ToString(CultureInfo.InvariantCulture), ct);

        return new ProviderShipmentResult(
            Succeeded: true,
            HttpStatus: confirmCode,
            ExternalId: extId,
            TrackingNumber: details.TrackingNumber,
            Barcode: details.Barcode ?? details.TrackingNumber,
            CarrierCode: carrierCode,
            CarrierName: carrierName,
            ConfirmedPrice: details.RealPrice ?? details.ConfirmedPrice,
            LabelUrl: $"{root}/shipments/{shipmentId}/barcode?format=pdf",
            LabelPdfBytes: label.Succeeded ? label.PdfBytes : null,
            RemoteStatus: details.RemoteStatus,
            Note: label.Succeeded
                ? "Kargonomi API üzerinden fiyat onaylandı ve resmi PDF etiket alındı."
                : "Kargonomi API üzerinden fiyat onaylandı; etiket taşıyıcı tarafından hazırlanıyor.");
    }

    public async Task<ProviderLabelResult> GetBarcodePdfAsync(string bearerToken, string? baseUrl, long shipmentId, CancellationToken ct)
    {
        var token = NormalizeToken(bearerToken);
        if (token is null)
            return new ProviderLabelResult(false, null, null, null, "Kargonomi API anahtarı yapılandırılmamış.");

        var root = ResolveRoot(baseUrl);
        using var client = httpFactory.CreateClient("CargoApi");
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{root}/shipments/{shipmentId}/barcode?format=pdf");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

        using var resp = await client.SendAsync(req, ct);
        var code = (int)resp.StatusCode;
        var rawBytes = await resp.Content.ReadAsByteArrayAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            var errText = Encoding.UTF8.GetString(rawBytes);
            return new ProviderLabelResult(false, code, null, null, $"Kargonomi barkod/PDF etiketi alınamadı (HTTP {code}): {ExtractApiError(errText, code)}");
        }

        if (rawBytes.Length == 0)
            return new ProviderLabelResult(false, code, null, null, "Kargonomi barkod yanıtı boş döndü.");

        if (IsValidPdfBytes(rawBytes))
            return new ProviderLabelResult(true, code, rawBytes, "application/pdf", null);

        var text = Encoding.UTF8.GetString(rawBytes).Trim();
        if (text.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) || text.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
            return new ProviderLabelResult(false, code, null, null, "Kargonomi etiketi yerine geçersiz HTML hata sayfası döndü.");

        if (text.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                var b64 = TryReadString(doc.RootElement, "data", "pdf", "barcode", "label");
                if (string.IsNullOrWhiteSpace(b64) && doc.RootElement.TryGetProperty("data", out var dataObj) && dataObj.ValueKind == JsonValueKind.Object)
                {
                    b64 = TryReadString(dataObj, "pdf", "barcode", "content", "file");
                }
                if (!string.IsNullOrWhiteSpace(b64))
                {
                    var cleaned = b64.Contains(',', StringComparison.Ordinal) && b64.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                        ? b64[(b64.IndexOf(',') + 1)..]
                        : b64;
                    var decoded = Convert.FromBase64String(cleaned.Trim());
                    if (IsValidPdfBytes(decoded))
                        return new ProviderLabelResult(true, code, decoded, "application/pdf", null);
                    return new ProviderLabelResult(false, code, null, null, "Kargonomi Base64 verisi geçerli bir PDF (%PDF-) başlığı içermiyor.");
                }
                if (doc.RootElement.TryGetProperty("data", out var dataVal) && dataVal.ValueKind is JsonValueKind.Array or JsonValueKind.Null)
                {
                    return new ProviderLabelResult(false, code, null, null, "Taşıyıcı barkod etiketi henüz hazırlanıyor; birkaç saniye sonra Etiketi Yenile ile tekrar deneyin.");
                }
                return new ProviderLabelResult(false, code, null, null, ExtractApiError(text, code));
            }
            catch (Exception ex) when (ex is JsonException or FormatException)
            {
                return new ProviderLabelResult(false, code, null, null, $"Kargonomi etiket yanıtı çözümlenemedi: {ex.Message}");
            }
        }

        return new ProviderLabelResult(false, code, null, null, "Kargonomi barkod yanıtı geçerli PDF veya Base64 formatında değil.");
    }

    internal static bool CancellationConfirmed(int code, string raw)
    {
        if (code == 204 && string.IsNullOrWhiteSpace(raw)) return true;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (root.TryGetProperty("success", out var success)) return success.ValueKind == JsonValueKind.True;
            return root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String
                && status.GetString()?.ToLowerInvariant() is "cancelled" or "canceled";
        }
        catch (JsonException) { return false; }
    }

    public async Task<ProviderCancelResult> CancelShipmentAsync(string? bearerToken, string? baseUrl, string? externalId, CancellationToken ct)
    {
        var token = NormalizeToken(bearerToken);
        if (token is null)
            return new ProviderCancelResult(false, null, "Token eksik", "Kargonomi API anahtarı yapılandırılmadığı için uzak iptal yapılamadı.");

        if (!long.TryParse(externalId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId) || numericId <= 0)
            return new ProviderCancelResult(false, null, "Geçersiz dış kimlik", "Kargonomi gönderi ID bilgisi eksik veya geçersiz.");

        var root = ResolveRoot(baseUrl);
        try
        {
            var bodyJson = JsonSerializer.Serialize(new { shipment_id = numericId });
            using var req = CreateJsonRequest(HttpMethod.Post, $"{root}/shipments/cancel", token);
            req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
            using var client = httpFactory.CreateClient("CargoApi");
            using var resp = await client.SendAsync(req, ct);
            var code = (int)resp.StatusCode;
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = ExtractApiError(raw, code);
                return new ProviderCancelResult(false, code, $"Uzak iptal reddedildi (HTTP {code})", $"Kargonomi iptal isteği başarısız (HTTP {code}): {err}");
            }
            if (!CancellationConfirmed(code, raw))
                return new ProviderCancelResult(false, code, "İptal doğrulanamadı.", "Taşıyıcı onayı alınamadı.");
            return new ProviderCancelResult(true, code, $"Kargonomi API üzerinden gönderi iptal edildi (HTTP {code}).");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Kargonomi iptal isteğinde bağlantı hatası ({ExtId}).", externalId);
            return new ProviderCancelResult(false, null, "Bağlantı hatası", $"Kargonomi iptal erişim hatası: {ex.Message}");
        }
    }

    public async Task<ProviderTrackingResult> GetShipmentAsync(string? bearerToken, string? baseUrl, string externalId, CancellationToken ct)
    {
        var token = NormalizeToken(bearerToken);
        if (token is null || string.IsNullOrWhiteSpace(externalId))
            return new ProviderTrackingResult(false, null, null, null, null, null, null, null, null, null, "Kargonomi kimlik veya gönderi bilgisi eksik.");

        var root = ResolveRoot(baseUrl);
        using var req = CreateJsonRequest(HttpMethod.Get, $"{root}/shipments/{Uri.EscapeDataString(externalId.Trim())}", token);
        using var client = httpFactory.CreateClient("CargoApi");
        using var resp = await client.SendAsync(req, ct);
        var code = (int)resp.StatusCode;
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            return new ProviderTrackingResult(false, code, null, null, null, null, null, null, null, null,
                $"Kargonomi gönderi sorgusu başarısız (HTTP {code}): {ExtractApiError(raw, code)}");
        }

        using var doc = JsonDocument.Parse(raw);
        var s = doc.RootElement.TryGetProperty("shipment", out var sh) ? sh
            : doc.RootElement.TryGetProperty("data", out var dt) ? dt
            : doc.RootElement;

        var rawStatus = TryReadString(s, "status_label", "status");
        var tracking = TryReadString(s, "shipping_webservice_tracking_code", "tracking_code", "tracking_number");
        var barcode = TryReadString(s, "shipping_webservice_barcode", "barcode");
        var providerName = TryReadString(s, "shipping_provider_name", "provider_name");
        var estPrice = TryReadDecimal(s, "estimated_price");
        var realPrice = TryReadDecimal(s, "real_price");

        return new ProviderTrackingResult(
            Succeeded: true,
            HttpStatus: code,
            Status: NormalizeStatus(rawStatus),
            RemoteStatus: rawStatus,
            TrackingNumber: tracking,
            Barcode: barcode,
            CarrierName: providerName,
            ConfirmedPrice: estPrice,
            RealPrice: realPrice,
            Note: string.IsNullOrWhiteSpace(rawStatus) ? "Kargonomi gönderisi sorgulandı" : $"Kargonomi durum: {rawStatus}");
    }

    public static bool IsValidPdfBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length < PdfMagic.Length || bytes.Length > MaxPdfBytes) return false;
        return bytes.AsSpan(0, PdfMagic.Length).SequenceEqual(PdfMagic);
    }

    public static (decimal? ExclVat, decimal? InclVat, bool Available, string? UnavailableReason) ParseKargonomiPrice(
        string? priceText,
        bool pricesIncludeVat = true,
        decimal vatRate = 20m)
    {
        if (string.IsNullOrWhiteSpace(priceText))
            return (null, null, false, "Fiyat bilgisi alınamadı");

        var trimmed = priceText.Trim();
        var lower = trimmed.ToLower(CultureInfo.GetCultureInfo("tr-TR"));
        if (lower.Contains("hizmet") || lower.Contains("uygun") || lower.Contains("bulunamad") || lower.Contains("unavailable"))
            return (null, null, false, trimmed);

        var numericToken = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        numericToken = numericToken.Replace("₺", "", StringComparison.Ordinal).Replace("TL", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (!TryMoney(numericToken, out var parsed) || parsed <= 0)
            return (null, null, false, trimmed);

        var safeVat = Math.Clamp(vatRate, 0m, 100m);
        var multiplier = 1m + (safeVat / 100m);

        if (pricesIncludeVat)
        {
            var incl = decimal.Round(parsed, 2, MidpointRounding.AwayFromZero);
            var excl = safeVat > 0m ? decimal.Round(incl / multiplier, 2, MidpointRounding.AwayFromZero) : incl;
            return (excl, incl, true, null);
        }
        else
        {
            var excl = decimal.Round(parsed, 2, MidpointRounding.AwayFromZero);
            var incl = decimal.Round(excl * multiplier, 2, MidpointRounding.AwayFromZero);
            return (excl, incl, true, null);
        }
    }

    private static bool TryMoney(string? value, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 48) return false;
        var text = value.Trim();
        if (text.Contains(',') && text.Contains('.'))
        {
            var tr = text.LastIndexOf(',') > text.LastIndexOf('.');
            var pattern = tr ? @"^[0-9]{1,3}(\.[0-9]{3})+,[0-9]{1,2}$" : @"^[0-9]{1,3}(,[0-9]{3})+\.[0-9]{1,2}$";
            if (!System.Text.RegularExpressions.Regex.IsMatch(text, pattern)) return false;
            text = text.Replace(tr ? "." : ",", "");
        }
        text = text.Replace(',', '.');
        var point = text.IndexOf('.');
        if (point >= 0 && (point == 0 || text.Length - point is < 2 or > 3)) return false;
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    public static string NormalizeStatus(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Hazırlanıyor";
        if (raw.TrimStart().StartsWith('{'))
        {
            try
            {
                using var json = JsonDocument.Parse(raw);
                var root = json.RootElement;
                if (!root.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.String)
                    return "Hazırlanıyor";
                raw = status.GetString() ?? "";
            }
            catch (JsonException) { return "Hazırlanıyor"; }
        }
        var s = raw.Trim().Replace('İ', 'i').ToLowerInvariant().Replace('_', ' ').Replace('-', ' ');
        if (s.Contains("draft") || s.Contains("taslak")) return "Taslak";
        if (s is "delivered" or "teslim edildi" or "teslim edildi." or "delivered successfully") return "Teslim Edildi";
        if (s is "out for delivery" or "dağıtımda") return "Dağıtımda";
        if (s is "undelivered" or "delivery failed" or "teslim edilemedi") return "Teslim Edilemedi";
        if (s.Contains("cancel") || s.Contains("iptal")) return "İptal Edildi";
        if (s.Contains("return") || s.Contains("iade")) return "İade Sürecinde";
        if (s.Contains("distribut") || s.Contains("dağıt") || s.Contains("dagit")) return "Dağıtımda";
        if (s.Contains("transit") || s.Contains("transfer") || s.Contains("yolda")) return "Transfer Merkezinde";
        if (s.Contains("ready") || s.Contains("accepted") || s.Contains("shipped") || s.Contains("webservice_order_created")) return "Kargoya Verildi";
        return "Hazırlanıyor";
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(Func<HttpRequestMessage> reqFactory, CancellationToken ct)
    {
        using var client = httpFactory.CreateClient("CargoApi");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var req = reqFactory();
            var resp = await client.SendAsync(req, ct);
            if ((int)resp.StatusCode is not (429 or 502 or 503 or 504) || attempt == 2)
                return resp;
            resp.Dispose();
            await Task.Delay(TimeSpan.FromMilliseconds(350 * (attempt + 1)), ct);
        }
        throw new ProviderUnavailableException("Kargonomi API isteği geçici hatalar nedeniyle tamamlanamadı.");
    }

    private static HttpRequestMessage CreateJsonRequest(HttpMethod method, string url, string token)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return req;
    }

    private static List<KargonomiLocationItem> ParseLocations(string raw)
    {
        var list = new List<KargonomiLocationItem>();
        using var doc = JsonDocument.Parse(raw);
        var arr = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement
            : doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array ? d : default;
        if (arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var el in arr.EnumerateArray())
        {
            if (el.TryGetProperty("id", out var idEl) && int.TryParse(idEl.ToString(), out var id))
            {
                var name = TryReadString(el, "name", "title") ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(name))
                    list.Add(new KargonomiLocationItem(id, name.Trim()));
            }
        }
        return list;
    }

    private static string ExtractCreditSummary(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("credit", out var dcr))
                return $"Bakiye: {dcr} TRY";
            if (doc.RootElement.TryGetProperty("credit", out var cr))
                return $"Bakiye: {cr} TRY";
        }
        catch (JsonException) { }
        return string.Empty;
    }

    private static string ExtractApiError(string raw, int statusCode)
    {
        if (string.IsNullOrWhiteSpace(raw)) return $"HTTP {statusCode}";
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                var msg = TryReadString(doc.RootElement, "message", "error", "detail");
                var details = new List<string>();
                if (doc.RootElement.TryGetProperty("errors", out var errs) && errs.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in errs.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var v in prop.Value.EnumerateArray())
                                if (v.GetString() is { Length: > 0 } s) details.Add($"{prop.Name}: {s}");
                        }
                        else if (prop.Value.GetString() is { Length: > 0 } s)
                            details.Add($"{prop.Name}: {s}");
                    }
                }
                if (details.Count > 0)
                    return string.IsNullOrWhiteSpace(msg) ? string.Join(" | ", details) : $"{msg} ({string.Join(" | ", details)})";
                if (!string.IsNullOrWhiteSpace(msg)) return msg;
            }
            catch (JsonException) { }
        }
        return trimmed.Length > 220 ? trimmed[..220] + "…" : trimmed;
    }

    private static string? TryReadString(JsonElement el, params string[] keys)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var k in keys)
        {
            if (el.TryGetProperty(k, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            {
                var s = v.ToString();
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
        }
        return null;
    }

    private static decimal? TryReadDecimal(JsonElement el, string key)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String && TryMoney(v.GetString(), out var ds)) return ds;
        return null;
    }

    public async Task<CarrierResourcesResult> ListWarehousesAsync(string? bearerToken, string? baseUrl, CancellationToken ct)
    {
        var token = NormalizeToken(bearerToken);
        if (token is null)
            return new CarrierResourcesResult(false, "warehouse", [], "Depoları çekmek için Kargonomi API anahtarını girin.");

        var root = ResolveRoot(baseUrl);
        try
        {
            using var client = httpFactory.CreateClient("CargoApi");

            string? creditSummary = null;
            using (var cReq = CreateJsonRequest(HttpMethod.Get, $"{root}/user/credit", token))
            using (var cResp = await client.SendAsync(cReq, ct))
            {
                var cCode = (int)cResp.StatusCode;
                var cRaw = await cResp.Content.ReadAsStringAsync(ct);
                if (!cResp.IsSuccessStatusCode)
                {
                    return new CarrierResourcesResult(false, "warehouse", [],
                        $"Kargonomi API kimlik doğrulaması başarısız (HTTP {cCode}): {ExtractApiError(cRaw, cCode)}");
                }
                creditSummary = ExtractCreditSummary(cRaw);
            }

            using var req = CreateJsonRequest(HttpMethod.Get, $"{root}/warehouses", token);
            using var resp = await client.SendAsync(req, ct);
            var code = (int)resp.StatusCode;
            var raw = await resp.Content.ReadAsStringAsync(ct);

            if (!resp.IsSuccessStatusCode)
            {
                if (code is 401 or 403 or 404)
                {
                    return new CarrierResourcesResult(true, "warehouse", [],
                        "Kargonomi API bağlantısı doğrulandı. Hesabınızın API anahtarı depo listeleme yetkisine açık değil; Depo ID değerini Kargonomi panelinizden alıp manuel girebilir veya boş bırakarak firma profilinizi kullanabilirsiniz.",
                        creditSummary);
                }
                return new CarrierResourcesResult(false, "warehouse", [], $"Kargonomi depoları alınamadı (HTTP {code}): {ExtractApiError(raw, code)}", creditSummary);
            }

            var items = new List<CarrierResourceOption>();
            using var doc = JsonDocument.Parse(raw);
            JsonElement arr = default;
            if (doc.RootElement.ValueKind == JsonValueKind.Array) arr = doc.RootElement;
            else if (doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array) arr = d;
            else if (doc.RootElement.TryGetProperty("warehouses", out var w) && w.ValueKind == JsonValueKind.Array) arr = w;

            if (arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    var id = el.TryGetProperty("id", out var idEl) ? idEl.ToString() : null;
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    var name = TryReadString(el, "name", "title", "sender_name") ?? $"Depo #{id}";
                    var city = TryReadString(el, "city_name", "state_name", "address");
                    items.Add(new CarrierResourceOption(id, name, city));
                }
            }

            return new CarrierResourcesResult(true, "warehouse", items,
                items.Count > 0 ? $"{items.Count} Kargonomi deposu çekildi." : "Kargonomi hesabınızda tanımlı depo bulunamadı; gönderici bilgileri firma profilinden alınacaktır.",
                creditSummary);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new CarrierResourcesResult(false, "warehouse", [], $"Kargonomi depo sorgusu hatası: {ex.Message}");
        }
    }

    private async Task<long?> TryResolveDefaultWarehouseIdAsync(string token, string root, CancellationToken ct)
    {
        var key = $"{root}:{Hashing.Sha256Hex(Encoding.UTF8.GetBytes(token))}";
        if (_warehouseCache.TryGetValue(key, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow)
            return cached.WarehouseId;

        try
        {
            using var client = httpFactory.CreateClient("CargoApi");
            using var req = CreateJsonRequest(HttpMethod.Get, $"{root}/warehouses", token);
            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                _warehouseCache[key] = (null, DateTimeOffset.UtcNow.AddMinutes(15));
                return null;
            }

            var raw = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(raw);
            JsonElement arr = default;
            if (doc.RootElement.ValueKind == JsonValueKind.Array) arr = doc.RootElement;
            else if (doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array) arr = d;
            else if (doc.RootElement.TryGetProperty("warehouses", out var w) && w.ValueKind == JsonValueKind.Array) arr = w;

            long? foundId = null;
            if (arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var idEl) && long.TryParse(idEl.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var wid) && wid > 0)
                    {
                        foundId = wid;
                        break;
                    }
                }
            }

            _warehouseCache[key] = (foundId, DateTimeOffset.UtcNow.AddHours(2));
            return foundId;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Kargonomi varsayılan depo sorgusu atlandı.");
            return null;
        }
    }

    internal static string? NormalizeTaxPlace(string? taxOffice)
    {
        if (string.IsNullOrWhiteSpace(taxOffice)) return null;
        var clean = taxOffice.Trim()
            .Replace(" Vergi Dairesi Müdürlüğü", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" Vergi Dairesi", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
        if (clean.Length == 0) return null;
        return clean.Length <= 20 ? clean : clean[..20].Trim();
    }

    private static string ResolveRoot(string? baseUrl) =>
        string.IsNullOrWhiteSpace(baseUrl) ? "https://app.kargonomi.com.tr/api/v1" : baseUrl.Trim().TrimEnd('/');
}
