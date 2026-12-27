using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GIBFramework.Base.Extensions;
using GIBFramework.DAL;
using GIBFramework.DAL.Catalog;
using GIBFramework.DAL.Tenants;
using GIBFramework.Models.Catalog;
using GIBFramework.Services.Messaging;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Services.Cargo;

public sealed class CargoService(
    SqlConnectionFactory connections,
    ICustomerRepository customers,
    ITenantRepository tenants,
    CargoCatalogStore catalog,
    KargonomiClient kargonomi,
    DirectCarrierApiClient directCarriers,
    MessagingSettingsService messagingSettings,
    SmtpMailer smtpMailer,
    NetgsmClient netgsm,
    IDataProtectionProvider dataProtection,
    IClock clock,
    ILogger<CargoService> logger)
{
    private IDataProtector Protector => dataProtection.CreateProtector("GIBFramework.CargoCredentials.v1");

    public Task<IReadOnlyList<ShippingProviderCapability>> GetCapabilitiesAsync(CancellationToken ct) =>
        catalog.GetCapabilitiesAsync(ct);

    public async Task<CargoCarrierView?> FindCarrierAsync(Guid tenantId, string? code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        var found = (await ReadCarriersAsync(conn, tenantId, ct))
            .FirstOrDefault(c => string.Equals(c.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));
        if (found is not null) return found;
        var def = await catalog.FindAsync(code, ct);
        return def is { IsActive: true }
            ? new CargoCarrierView(Guid.Empty, def.Code, def.BrandName, def.LegalTitle, def.TaxOffice, def.TaxId, def.Website,
                def.IsAggregator, true, def.IsDefault, def.ApiBaseUrl, null, false, null, clock.UtcNow)
            : null;
    }

    public async Task EnsureCarriersSeededAsync(Guid tenantId, string actor, bool syncCustomers, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var definitions = await catalog.GetAllAsync(ct);
        // Kargo ekranını ilk kez aynı anda açan kullanıcılar aynı taşıyıcıyı iki kez eklemesin.
        await using var gate = await connections.AcquireTenantLockAsync(tenantId, "cargo-carriers", ct, waitMilliseconds: 15000);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);

        await using (var del = conn.Command("""
            DELETE cc
            FROM dbo.CargoCarriers cc
            INNER JOIN dbo.CargoCarrierDefinitions d ON d.Code = cc.Code
            WHERE cc.TenantId = @t AND d.IsActive = 0;
            """))
        {
            await del.With("@t", tenantId).ExecuteNonQueryAsync(ct);
        }

        foreach (var c in definitions.Where(d => d.IsActive))
        {
            await using var cmd = conn.Command("""
                IF NOT EXISTS (SELECT 1 FROM dbo.CargoCarriers WHERE TenantId = @t AND Code = @code)
                BEGIN
                    INSERT dbo.CargoCarriers
                        (Id, TenantId, Code, BrandName, LegalTitle, TaxOffice, TaxId, Website, IsAggregator, IsEnabled, IsDefault, ApiBaseUrl, UpdatedAt)
                    VALUES
                        (@id, @t, @code, @brand, @title, @vd, @vkn, @web, @agg, 1, @def, @api, @at);
                END
                """);
            await cmd.With("@id", Guid.CreateVersion7(now)).With("@t", tenantId).With("@code", c.Code)
                .With("@brand", c.BrandName).With("@title", c.LegalTitle).With("@vd", c.TaxOffice)
                .With("@vkn", c.TaxId).With("@web", c.Website).With("@agg", c.IsAggregator)
                .With("@def", false).With("@api", c.ApiBaseUrl).With("@at", now)
                .ExecuteNonQueryAsync(ct);
        }

        await NormalizeDefaultAsync(conn, tenantId, null, ct);
        if (syncCustomers)
        {
            await SyncCarriersToCustomersAsync(conn, tenantId, actor, now, ct);
        }
    }

    private async Task SyncCarriersToCustomersAsync(SqlConnection conn, Guid tenantId, string actor, DateTimeOffset now, CancellationToken ct)
    {
        var list = await ReadCarriersAsync(conn, tenantId, ct);
        foreach (var carrier in list.Where(c => c.TaxId is { Length: 10 }))
        {
            // Var olan cari kart kullanıcının verisidir; adresi, e-postası ve etiketi eşitleme sırasında ezilmez.
            var customer = await customers.GetByTaxIdAsync(tenantId, carrier.TaxId!, ct);
            if (customer is not null)
            {
                await LinkAsync(customer.Id, carrier.Id);
                continue;
            }

            customer = new Customer
            {
                Id = carrier.SyncedCustomerId ?? Guid.CreateVersion7(now),
                TenantId = tenantId,
                TaxId = carrier.TaxId!,
                Title = carrier.LegalTitle,
                Regime = BookkeepingRegime.Bilanco,
                TaxOffice = carrier.TaxOffice,
                Country = "Türkiye",
                IsEFaturaRegistered = false,
                Notes = $"Kargo Taşıyıcı Firması ({carrier.BrandName})",
                IsActive = true,
                CreatedBy = actor,
                CreatedAt = now,
                UpdatedAt = now,
            };
            await customers.UpsertAsync(customer, ct);
            await LinkAsync(customer.Id, carrier.Id);
        }

        async Task LinkAsync(Guid customerId, Guid carrierId)
        {
            await using var link = conn.Command("UPDATE dbo.CargoCarriers SET SyncedCustomerId = @cid WHERE Id = @id AND TenantId = @t");
            await link.With("@cid", customerId).With("@id", carrierId).With("@t", tenantId).ExecuteNonQueryAsync(ct);
        }
    }

    public async Task<IReadOnlyList<CargoCarrierView>> ListCarriersAsync(Guid tenantId, string actor, CancellationToken ct)
    {
        await EnsureCarriersSeededAsync(tenantId, actor, syncCustomers: false, ct);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        return await ReadCarriersAsync(conn, tenantId, ct);
    }

    private static bool IsHttps(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0;

    private static bool SameHost(string? left, string? right) =>
        string.IsNullOrWhiteSpace(left) ? string.IsNullOrWhiteSpace(right)
            : Uri.TryCreate(left.Trim(), UriKind.Absolute, out var a) && Uri.TryCreate(right?.Trim(), UriKind.Absolute, out var b)
                && string.Equals(a.Authority, b.Authority, StringComparison.OrdinalIgnoreCase);

    private static async Task NormalizeDefaultAsync(SqlConnection conn, Guid tenantId, SqlTransaction? tx, CancellationToken ct)
    {
        await using var cmd = conn.Command("""
            DECLARE @preferred uniqueidentifier;
            SELECT TOP (1) @preferred = Id FROM dbo.CargoCarriers WITH (UPDLOCK,HOLDLOCK)
            WHERE TenantId = @t AND IsEnabled = 1
            ORDER BY IsDefault DESC, IsAggregator DESC, Code;
            UPDATE dbo.CargoCarriers SET IsDefault = CASE WHEN Id = @preferred THEN 1 ELSE 0 END
            WHERE TenantId = @t AND IsDefault <> CASE WHEN Id = @preferred THEN 1 ELSE 0 END;
            """, tx);
        await cmd.With("@t", tenantId).ExecuteNonQueryAsync(ct);
    }

    private async Task<HashSet<string>> EnabledAsync(Guid tenantId, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        return (await ReadCarriersAsync(conn, tenantId, ct)).Where(x => x.IsEnabled)
            .Select(x => x.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public async Task<CargoCarrierView> UpdateCarrierAsync(Guid tenantId, string code, UpdateCargoCarrierRequest req, string actor, CancellationToken ct)
    {
        if (await catalog.IsExcludedCarrierAsync(code, ct))
            throw new ValidationFailedException("CARGO_CARRIER_EXCLUDED", $"'{code}' kargo firması sistemden kaldırılmıştır ve yapılandırılamaz.", []);

        await EnsureCarriersSeededAsync(tenantId, actor, syncCustomers: false, ct);
        if (await FindCarrierAsync(tenantId, code, ct) is null)
            throw new NotFoundException("Kargo firması bulunamadı.");
        if (!string.IsNullOrWhiteSpace(req.ApiBaseUrl) && !IsHttps(req.ApiBaseUrl))
            throw new ValidationFailedException("INVALID_URL", "Kargo API adresi kullanıcı bilgisi içermeyen bir HTTPS adresi olmalıdır.", []);
        var (stored, storedUrl, _) = await GetCarrierFullCredentialsAsync(tenantId, code, ct);
        if (!SameHost(storedUrl, req.ApiBaseUrl)
            && ((stored.ApiKey is not null && string.IsNullOrWhiteSpace(req.ApiKey)) || (stored.ApiSecret is not null && string.IsNullOrWhiteSpace(req.ApiSecret))))
            throw new ValidationFailedException("PROFILE_HOST_SECRET_RESET_REQUIRED", "Kargo API adresi değişti. API anahtarını ve parolayı yeniden girin.", []);
        var now = clock.UtcNow;
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        if (req.IsDefault && req.IsEnabled)
        {
            await using var clr = conn.Command("UPDATE dbo.CargoCarriers SET IsDefault = 0 WHERE TenantId = @t", tx);
            await clr.With("@t", tenantId).ExecuteNonQueryAsync(ct);
        }

        var normalizedKey = string.Equals(code, "Kargonomi", StringComparison.OrdinalIgnoreCase)
            ? KargonomiClient.NormalizeToken(req.ApiKey)
            : string.IsNullOrWhiteSpace(req.ApiKey) ? null : req.ApiKey.Trim();
        var normalizedSecret = string.IsNullOrWhiteSpace(req.ApiSecret) ? null : req.ApiSecret.Trim();

        string? protKey = string.IsNullOrEmpty(normalizedKey) ? null : Protector.Protect(normalizedKey);
        string? protSec = string.IsNullOrEmpty(normalizedSecret) ? null : Protector.Protect(normalizedSecret);
        string? settingsJson = req.Settings is null ? null : JsonDefaults.Serialize(req.Settings);

        await using var cmd = conn.Command("""
            UPDATE dbo.CargoCarriers
               SET LegalTitle = @title, TaxOffice = @vd, TaxId = @vkn, IsEnabled = @en, IsDefault = @def,
                   ApiBaseUrl = @api, AccountCode = @acc,
                   ApiKeyProtected = COALESCE(@k, ApiKeyProtected),
                   ApiSecretProtected = COALESCE(@s, ApiSecretProtected),
                   SettingsJson = COALESCE(@sj, SettingsJson),
                   UpdatedAt = @at
             WHERE TenantId = @t AND Code = @code;
            """, tx);
        await cmd.With("@title", req.LegalTitle.Trim()).With("@vd", req.TaxOffice?.Trim()).With("@vkn", req.TaxId?.Trim())
            .With("@en", req.IsEnabled).With("@def", req.IsDefault && req.IsEnabled).With("@api", req.ApiBaseUrl?.Trim())
            .With("@acc", req.AccountCode?.Trim()).WithMax("@k", protKey).WithMax("@s", protSec).WithMax("@sj", settingsJson)
            .With("@at", now).With("@t", tenantId).With("@code", code).ExecuteNonQueryAsync(ct);

        await NormalizeDefaultAsync(conn, tenantId, tx, ct);
        await tx.CommitAsync(ct);
        await SyncCarriersToCustomersAsync(conn, tenantId, actor, now, ct);
        return (await ReadCarriersAsync(conn, tenantId, ct)).First(c => c.Code == code);
    }

    public async Task<CargoQuoteComparisonResult> CompareQuotesLiveAsync(Guid tenantId, string actor, CargoQuoteRequest req, CancellationToken ct)
    {
        await EnsureCarriersSeededAsync(tenantId, actor, syncCustomers: false, ct);
        var (creds, url, accCode) = await GetCarrierFullCredentialsAsync(tenantId, "Kargonomi", ct);
        var now = clock.UtcNow;

        if (string.IsNullOrWhiteSpace(creds.ApiKey))
        {
            return new CargoQuoteComparisonResult(
                Succeeded: false,
                RequiresConfiguration: true,
                ExternalShipmentId: null,
                Quotes: [],
                QuotedAt: now,
                Message: "Canlı kargo fiyat karşılaştırması için Kargo Ayarları ekranından Kargonomi API anahtarınızı (Bearer Token) tanımlayın.");
        }

        var sender = await ResolveSenderInfoAsync(tenantId, req.SenderName, req.SenderPhone, req.SenderCity, req.SenderDistrict, req.SenderAddress, ct);
        long? warehouseId = long.TryParse(accCode, NumberStyles.Integer, CultureInfo.InvariantCulture, out var wh) && wh > 0 ? wh : null;

        var draftReq = new CreateCargoShipmentRequest(
            OrderId: null,
            InvoiceId: null,
            CarrierCode: "Kargonomi",
            UseKargonomi: true,
            SelectCheapest: true,
            ReceiverName: string.IsNullOrWhiteSpace(req.ReceiverName) ? "Fiyat Sorgu Alıcısı" : req.ReceiverName.Trim(),
            ReceiverPhone: string.IsNullOrWhiteSpace(req.ReceiverPhone) ? "5000000000" : req.ReceiverPhone.Trim(),
            ReceiverCity: string.IsNullOrWhiteSpace(req.City) ? "İstanbul" : req.City.Trim(),
            ReceiverDistrict: req.District,
            ReceiverAddress: string.IsNullOrWhiteSpace(req.ReceiverAddress) || req.ReceiverAddress.Trim().Length < 10
                ? $"{req.District ?? "Merkez"} Mahallesi {req.City} Merkez Adres"
                : req.ReceiverAddress.Trim(),
            WeightKg: req.WeightKg,
            Desi: Math.Max(0.5m, req.Desi),
            PackageCount: Math.Max(1, req.Packages?.Count ?? req.PackageCount),
            ReceiverEmail: req.ReceiverEmail,
            ExistingExternalShipmentId: req.ExistingExternalShipmentId,
            ContentDescription: req.ContentDescription,
            ReceiverTaxId: req.ReceiverTaxId,
            ReceiverTaxOffice: req.ReceiverTaxOffice,
            ReceiverPhone2: req.ReceiverPhone2,
            Packages: req.Packages);

        try
        {
            var settings = await GetCarrierSettingsAsync(tenantId, "Kargonomi", ct);
            var (extId, _) = await kargonomi.CreateOrUpdateDraftAsync(creds.ApiKey, url, warehouseId, sender, draftReq, ct);
            return await kargonomi.ComparePricesAsync(creds.ApiKey, url, extId, ct, settings.PricesIncludeVat, settings.VatRate);
        }
        catch (ValidationFailedException ex)
        {
            return new CargoQuoteComparisonResult(false, false, req.ExistingExternalShipmentId, [], now, ex.Message, 422);
        }
        catch (ProviderUnavailableException ex)
        {
            return new CargoQuoteComparisonResult(false, false, req.ExistingExternalShipmentId, [], now, ex.Message, 502);
        }
    }

    public async Task<CarrierResourcesResult> FetchCarrierResourcesAsync(Guid tenantId, string code, FetchCarrierResourcesRequest? overrideReq, string actor, CancellationToken ct)
    {
        if (await catalog.IsExcludedCarrierAsync(code, ct))
            return new CarrierResourcesResult(false, "none", [], $"'{code}' taşıyıcısı sistemden kaldırılmıştır.");

        await EnsureCarriersSeededAsync(tenantId, actor, syncCustomers: false, ct);
        var (creds, savedUrl, savedAcc) = await GetCarrierFullCredentialsAsync(tenantId, code, ct);

        if (!string.IsNullOrWhiteSpace(overrideReq?.ApiBaseUrl))
        {
            if (!IsHttps(overrideReq.ApiBaseUrl))
                return new CarrierResourcesResult(false, "none", [], "Kargo API adresi kullanıcı bilgisi içermeyen bir HTTPS adresi olmalıdır.");
            // Henüz kaydedilmemiş bir adrese kayıtlı anahtar gönderilmez.
            if (!SameHost(savedUrl, overrideReq.ApiBaseUrl)) creds = (null, null);
        }

        var effectiveUrl = !string.IsNullOrWhiteSpace(overrideReq?.ApiBaseUrl) ? overrideReq.ApiBaseUrl.Trim() : savedUrl;
        var effectiveAcc = !string.IsNullOrWhiteSpace(overrideReq?.AccountCode) ? overrideReq.AccountCode.Trim() : savedAcc;
        var effectiveKey = !string.IsNullOrWhiteSpace(overrideReq?.ApiKey) ? overrideReq.ApiKey.Trim() : creds.ApiKey;
        var effectiveSec = !string.IsNullOrWhiteSpace(overrideReq?.ApiSecret) ? overrideReq.ApiSecret.Trim() : creds.ApiSecret;

        if (string.Equals(code, "Kargonomi", StringComparison.OrdinalIgnoreCase))
            return await kargonomi.ListWarehousesAsync(effectiveKey, effectiveUrl, ct);

        var carrier = await FindCarrierAsync(tenantId, code, ct);
        return await directCarriers.FetchResourcesAsync(code, carrier?.BrandName ?? code, effectiveUrl ?? carrier?.ApiBaseUrl, effectiveAcc, effectiveKey, effectiveSec, ct);
    }

    public async Task<(bool Connected, int? HttpStatus, string Message)> TestCarrierAsync(Guid tenantId, string code, string actor, CancellationToken ct)
    {
        if (await catalog.IsExcludedCarrierAsync(code, ct))
            return (false, 400, $"'{code}' taşıyıcısı sistemden kaldırılmıştır.");

        await EnsureCarriersSeededAsync(tenantId, actor, syncCustomers: false, ct);
        if (string.Equals(code, "Kargonomi", StringComparison.OrdinalIgnoreCase))
        {
            var (tok, kurl) = await GetCarrierCredentialsAsync(tenantId, "Kargonomi", ct);
            return await kargonomi.TestConnectionAsync(tok.ApiKey, kurl, ct);
        }

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        var carrier = (await ReadCarriersAsync(conn, tenantId, ct)).FirstOrDefault(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase))
            ?? throw new NotFoundException("Kargo firması bulunamadı.");
        var (creds, url) = await GetCarrierCredentialsAsync(tenantId, carrier.Code, ct);
        return await directCarriers.TestConnectionAsync(carrier.Code, carrier.BrandName, url ?? carrier.ApiBaseUrl, carrier.AccountCode, creds.ApiKey, creds.ApiSecret, ct);
    }

    public async Task<CargoShipmentView> SyncTrackingAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        var current = await GetShipmentAsync(tenantId, id, ct);
        var now = clock.UtcNow;

        if (current.Aggregator == "Kargonomi")
        {
            if (string.IsNullOrWhiteSpace(current.ExternalShipmentId))
                throw new ConflictException("CARGO_EXTERNAL_ID_MISSING", "Bu Kargonomi gönderisinin uzak gönderi kimliği (ExternalShipmentId) yok.");

            var (tok, url) = await GetCarrierCredentialsAsync(tenantId, "Kargonomi", ct);
            var res = await kargonomi.GetShipmentAsync(tok.ApiKey, url, current.ExternalShipmentId, ct);
            if (!res.Succeeded)
                throw new ProviderUnavailableException(res.ErrorMessage ?? "Kargonomi takip sorgusu başarısız oldu.");

            var nextStatus = string.IsNullOrWhiteSpace(res.Status) ? current.Status : res.Status;
            if (nextStatus == "İptal Edildi")
                return await ApplyCancellationAsync(tenantId, id, current, res.Note ?? nextStatus, "Kargonomi", "Taşıyıcı iptali", ct);
            if (current.Status == "İptal Edildi") return current;
            var history = AppendMovementIfChanged(current.History, now, nextStatus, "Kargonomi API", res.Note ?? nextStatus);

            await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
            await using var cmd = conn.Command("""
                UPDATE dbo.CargoShipments
                   SET Status = @st,
                       RemoteStatus = COALESCE(@rst, RemoteStatus),
                       TrackingNumber = COALESCE(@trk, TrackingNumber),
                       Barcode = COALESCE(@brk, Barcode),
                       CarrierName = COALESCE(@cn, CarrierName),
                       ConfirmedPrice = COALESCE(@cp, ConfirmedPrice),
                       ActualCost = COALESCE(@ac, ActualCost),
                       ProviderError = NULL,
                       TrackingHistoryJson = @h,
                       UpdatedAt = @at
                 WHERE Id = @id AND TenantId = @t;
                """);
            await cmd.With("@st", nextStatus).With("@rst", res.RemoteStatus).With("@trk", res.TrackingNumber)
                .With("@brk", res.Barcode).With("@cn", res.CarrierName).With("@cp", res.ConfirmedPrice)
                .With("@ac", res.RealPrice).WithMax("@h", JsonDefaults.Serialize(history))
                .With("@at", now).With("@id", id).With("@t", tenantId).ExecuteNonQueryAsync(ct);

            var synced = await GetShipmentAsync(tenantId, id, ct);
            if (synced.NotificationSentAt is null && synced.Status != "İptal Edildi" && !string.IsNullOrWhiteSpace(synced.TrackingNumber ?? synced.Barcode))
            {
                await SendShipmentNotificationAsync(tenantId, id, null, null, force: false, ct);
                return await GetShipmentAsync(tenantId, id, ct);
            }
            return synced;
        }

        if (!string.IsNullOrWhiteSpace(current.TrackingNumber) || !string.IsNullOrWhiteSpace(current.ExternalShipmentId))
        {
            var (dCreds, dUrl, accCode) = await GetCarrierFullCredentialsAsync(tenantId, current.CarrierCode, ct);
            var res = await directCarriers.TrackShipmentAsync(
                current.CarrierCode, dUrl, accCode, dCreds.ApiKey, dCreds.ApiSecret,
                current.ExternalShipmentId ?? current.TrackingNumber!, ct);
            if (!res.Succeeded)
                throw new ProviderUnavailableException(res.ErrorMessage ?? $"{current.CarrierName} takip sorgusu başarısız oldu.");

            if (!string.IsNullOrWhiteSpace(res.Status))
                return await AdvanceStatusAsync(tenantId, id, res.Status, current.CarrierName, res.Note ?? res.Status, ct);
        }

        return current;
    }

    public async Task<CargoShipmentView> CreateShipmentAsync(Guid tenantId, CreateCargoShipmentRequest req, string actor, CancellationToken ct)
    {
        if (await catalog.IsExcludedCarrierAsync(req.CarrierCode, ct))
            throw new ValidationFailedException("CARGO_CARRIER_EXCLUDED", $"'{req.CarrierCode}' kargo firması sistemden kaldırılmıştır ve yeni gönderi oluşturulamaz.", []);

        await EnsureCarriersSeededAsync(tenantId, actor, syncCustomers: false, ct);
        var sender = await ResolveSenderInfoAsync(tenantId, req.SenderName, req.SenderPhone, req.SenderCity, req.SenderDistrict, req.SenderAddress, ct);
        var now = clock.UtcNow;

        var useKargonomi = req.UseKargonomi || string.Equals(req.CarrierCode, "Kargonomi", StringComparison.OrdinalIgnoreCase);
        var carrierCode = string.IsNullOrWhiteSpace(req.CarrierCode) ? "Kargonomi" : req.CarrierCode.Trim();
        var enabled = await EnabledAsync(tenantId, ct);
        if (!enabled.Contains(carrierCode) || (useKargonomi && !enabled.Contains("Kargonomi")))
            throw new ValidationFailedException("CARGO_DISABLED", "Etkin bir taşıyıcı seçin.", []);
        if (req.WeightKg <= 0 || req.PackageCount is < 1 or > 1000
            || req.Packages is { Count: > 0 } packs && (packs.Count != req.PackageCount || packs.Any(p => p.WeightKg <= 0)))
            throw new ValidationFailedException("CARGO_PACKAGES", "Paket sayısını ve fiziksel ağırlıkları kontrol edin.", []);
        var carrierName = (await FindCarrierAsync(tenantId, carrierCode, ct))?.BrandName ?? carrierCode;

        IReadOnlyList<CargoQuote> quotes = [];
        string? extId = null;
        string? tracking = null;
        string? barcode = null;
        string? labelUrl = null;
        byte[]? labelPdfBytes = null;
        decimal quotedPrice = 0m;
        decimal? confirmedPrice = null;
        string? remoteStatus = null;
        string initialStatus;
        string apiNote;

        if (useKargonomi)
        {
            var (kCreds, kUrl, accCode) = await GetCarrierFullCredentialsAsync(tenantId, "Kargonomi", ct);
            if (string.IsNullOrWhiteSpace(kCreds.ApiKey))
            {
                throw new ValidationFailedException("KARGONOMI_NOT_CONFIGURED",
                    "Kargonomi API anahtarı (Bearer Token) yapılandırılmamış. Lütfen Kargo Ayarları ekranından Kargonomi API anahtarınızı kaydedin.", []);
            }

            var kSettings = await GetCarrierSettingsAsync(tenantId, "Kargonomi", ct);
            long? warehouseId = long.TryParse(accCode, NumberStyles.Integer, CultureInfo.InvariantCulture, out var wh) && wh > 0 ? wh : null;
            var (kShipmentId, draftRawStatus) = await kargonomi.CreateOrUpdateDraftAsync(kCreds.ApiKey, kUrl, warehouseId, sender, req, ct);
            extId = kShipmentId.ToString(CultureInfo.InvariantCulture);

            var cmp = await kargonomi.ComparePricesAsync(kCreds.ApiKey, kUrl, kShipmentId, ct, kSettings.PricesIncludeVat, kSettings.VatRate);
            quotes = cmp.Quotes;

            var eligible = quotes.Where(q => q.Available && q.PriceInclVat > 0 && enabled.Contains(q.CarrierCode));
            var chosenQuote = req.SelectCheapest
                ? eligible.OrderBy(q => q.PriceInclVat).FirstOrDefault()
                : eligible.FirstOrDefault(q => string.Equals(q.CarrierCode, carrierCode, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrWhiteSpace(req.SelectedProviderId) || q.ProviderId == req.SelectedProviderId));
            if (chosenQuote is null && !req.SaveAsDraft)
                throw new ConflictException("CARGO_QUOTE_CHANGED", "Etkin taşıyıcı ve teklif eşleşmedi. Teklifleri yenileyin.");

            if (chosenQuote is not null)
            {
                carrierCode = chosenQuote.CarrierCode;
                carrierName = chosenQuote.CarrierName;
                quotedPrice = chosenQuote.PriceInclVat ?? 0m;
            }

            if (req.SaveAsDraft)
            {
                initialStatus = "Taslak";
                remoteStatus = draftRawStatus ?? "draft";
                apiNote = "Kargonomi taslak gönderi oluşturuldu; fiyat onayı bekleniyor.";
            }
            else
            {
                var providerIdToConfirm = chosenQuote!.ProviderId;
                var confirm = await kargonomi.ConfirmShippingPriceAsync(kCreds.ApiKey, kUrl, kShipmentId, providerIdToConfirm, false, ct);
                if (!confirm.Succeeded)
                {
                    throw new ProviderUnavailableException(confirm.ErrorMessage ?? "Kargonomi fiyat onayı başarısız oldu.");
                }

                tracking = confirm.TrackingNumber;
                barcode = confirm.Barcode;
                if (!string.IsNullOrWhiteSpace(confirm.CarrierName)) carrierName = confirm.CarrierName;
                if (!string.IsNullOrWhiteSpace(confirm.CarrierCode)) carrierCode = confirm.CarrierCode;
                confirmedPrice = confirm.ConfirmedPrice ?? (quotedPrice > 0 ? quotedPrice : null);
                if (confirmedPrice is > 0) quotedPrice = confirmedPrice.Value;
                labelUrl = confirm.LabelUrl;
                labelPdfBytes = confirm.LabelPdfBytes;
                remoteStatus = confirm.RemoteStatus;
                initialStatus = KargonomiClient.NormalizeStatus(confirm.RemoteStatus);
                if (initialStatus == "Taslak") initialStatus = "Hazırlanıyor";
                apiNote = confirm.Note;
            }
        }
        else
        {
            var (dCreds, dUrl, accCode) = await GetCarrierFullCredentialsAsync(tenantId, carrierCode, ct);
            var direct = await directCarriers.CreateShipmentAsync(carrierCode, carrierName, dUrl, accCode, dCreds.ApiKey, dCreds.ApiSecret, sender, req, ct);
            if (!direct.Succeeded)
            {
                if (direct.HttpStatus is null && direct.Note == "Kimlik bilgisi eksik")
                    throw new ValidationFailedException("CARGO_CREDENTIALS_MISSING", direct.ErrorMessage ?? "Kargo API kimlik bilgileri eksik.", []);
                throw new ProviderUnavailableException(direct.ErrorMessage ?? $"{carrierName} gönderi oluşturma başarısız oldu.");
            }

            extId = direct.ExternalId;
            tracking = direct.TrackingNumber;
            barcode = direct.Barcode;
            labelUrl = direct.LabelUrl;
            labelPdfBytes = direct.LabelPdfBytes;
            remoteStatus = direct.RemoteStatus;
            initialStatus = "Hazırlanıyor";
            apiNote = direct.Note;
        }

        var id = Guid.CreateVersion7(now);
        List<CargoMovement> history = [new(now, initialStatus, req.ReceiverCity.Trim(), apiNote)];
        string? labelB64 = labelPdfBytes is { Length: > 0 } ? Convert.ToBase64String(labelPdfBytes) : null;
        DateTimeOffset? labelFetchedAt = labelB64 is not null ? now : null;

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            INSERT dbo.CargoShipments
                (Id, TenantId, OrderId, InvoiceId, CarrierCode, CarrierName, Aggregator, ExternalShipmentId, TrackingNumber, Barcode,
                 LabelFormat, LabelUrl, LabelDataBase64, LabelMimeType, LabelFetchedAt, Status, RemoteStatus,
                 SenderName, SenderPhone, SenderCity, SenderDistrict, SenderAddress,
                 ReceiverName, ReceiverPhone, ReceiverEmail, ReceiverCity, ReceiverDistrict, ReceiverAddress,
                 WeightKg, Desi, PackageCount, QuotedPrice, ConfirmedPrice, Currency, QuotesJson, TrackingHistoryJson, CreatedBy, CreatedAt, UpdatedAt)
            VALUES
                (@id, @t, @oid, @iid, @cc, @cn, @agg, @ext, @trk, @brk,
                 'PDF', @lurl, @lb64, @lmime, @lfat, @st, @rst,
                 @sn, @sp, @sc, @sd, @sa,
                 @rn, @rp, @re, @rc, @rd, @ra,
                 @wt, @desi, @pkg, @qp, @cp, 'TRY', @qj, @hj, @by, @at, @at);
            """);
        await cmd.With("@id", id).With("@t", tenantId).With("@oid", req.OrderId).With("@iid", req.InvoiceId)
            .With("@cc", carrierCode).With("@cn", carrierName).With("@agg", useKargonomi ? "Kargonomi" : "Direct")
            .With("@ext", extId).With("@trk", tracking).With("@brk", barcode)
            .With("@lurl", labelUrl).WithMax("@lb64", labelB64).With("@lmime", labelB64 is not null ? "application/pdf" : null).With("@lfat", labelFetchedAt)
            .With("@st", initialStatus).With("@rst", remoteStatus)
            .With("@sn", sender.Name).With("@sp", sender.Phone).With("@sc", sender.City).With("@sd", sender.District).With("@sa", sender.Address)
            .With("@rn", req.ReceiverName.Trim()).With("@rp", req.ReceiverPhone?.Trim()).With("@re", string.IsNullOrWhiteSpace(req.ReceiverEmail) ? null : req.ReceiverEmail.Trim())
            .With("@rc", req.ReceiverCity.Trim()).With("@rd", req.ReceiverDistrict?.Trim()).With("@ra", req.ReceiverAddress.Trim())
            .With("@wt", Math.Max(0.1m, req.WeightKg)).With("@desi", Math.Max(0.1m, req.Desi)).With("@pkg", Math.Max(1, req.PackageCount))
            .With("@qp", quotedPrice).With("@cp", confirmedPrice)
            .WithMax("@qj", JsonDefaults.Serialize(quotes)).WithMax("@hj", JsonDefaults.Serialize(history))
            .With("@by", actor).With("@at", now)
            .ExecuteNonQueryAsync(ct);

        if (req.OrderId is { } oid)
        {
            await using var upd = conn.Command("UPDATE dbo.Orders SET CargoShipmentId = @sid, UpdatedAt = @at WHERE Id = @oid AND TenantId = @t");
            await upd.With("@sid", id).With("@at", now).With("@oid", oid).With("@t", tenantId).ExecuteNonQueryAsync(ct);
        }

        var effectiveCost = confirmedPrice ?? (initialStatus != "Taslak" ? quotedPrice : 0m);
        if (initialStatus != "Taslak" && effectiveCost > 0)
        {
            await RecordCargoLedgerEntryAsync(conn, tenantId, id, carrierName, tracking ?? extId ?? id.ToString("N")[..10], req.ReceiverName.Trim(), effectiveCost, actor, now, ct);
        }

        var createdView = await GetShipmentAsync(tenantId, id, ct);

        if (initialStatus != "Taslak")
        {
            if (!string.IsNullOrWhiteSpace(createdView.TrackingNumber ?? createdView.Barcode))
            {
                await SendShipmentNotificationAsync(tenantId, id, req.ReceiverEmail, req.ReceiverPhone, force: false, ct);
                return await GetShipmentAsync(tenantId, id, ct);
            }
            await AdvanceStatusAsync(tenantId, id, createdView.Status, "Bildirim Sistemi",
                "Takip numarası taşıyıcıdan henüz atanmadı; barkod hazır olduğunda SMS/E-posta bildirimi otomatik gönderilecektir.", ct);
            return await GetShipmentAsync(tenantId, id, ct);
        }

        return createdView;
    }

    public async Task<CargoShipmentView> ConfirmShipmentAsync(Guid tenantId, Guid id, ConfirmCargoShipmentRequest req, string actor, CancellationToken ct)
    {
        var current = await GetShipmentAsync(tenantId, id, ct);
        if (current.Aggregator != "Kargonomi" || string.IsNullOrWhiteSpace(current.ExternalShipmentId))
            throw new ConflictException("CARGO_CONFIRM_UNSUPPORTED", "Yalnızca Kargonomi taslak gönderileri bu işlemle onaylanabilir.");
        if (current.Status != "Taslak")
            throw new ConflictException("CARGO_ALREADY_CONFIRMED", $"Bu gönderi zaten '{current.Status}' durumunda.");

        if (!long.TryParse(current.ExternalShipmentId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId))
            throw new ConflictException("CARGO_INVALID_EXT_ID", "Geçersiz Kargonomi gönderi ID.");

        var (kCreds, kUrl) = await GetCarrierCredentialsAsync(tenantId, "Kargonomi", ct);
        var confirm = await kargonomi.ConfirmShippingPriceAsync(kCreds.ApiKey ?? string.Empty, kUrl, numericId,
            req.SelectCheapest ? "-1" : (req.ProviderId ?? req.CarrierCode), req.SelectCheapest, ct);
        if (!confirm.Succeeded)
            throw new ProviderUnavailableException(confirm.ErrorMessage ?? "Kargonomi fiyat onayı başarısız oldu.");

        var now = clock.UtcNow;
        var nextStatus = KargonomiClient.NormalizeStatus(confirm.RemoteStatus);
        if (nextStatus == "Taslak") nextStatus = "Hazırlanıyor";
        var history = current.History.Append(new CargoMovement(now, nextStatus, current.ReceiverCity, confirm.Note)).ToList();
        var labelB64 = confirm.LabelPdfBytes is { Length: > 0 } ? Convert.ToBase64String(confirm.LabelPdfBytes) : null;
        var finalPrice = confirm.ConfirmedPrice ?? current.QuotedPrice;

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            UPDATE dbo.CargoShipments
               SET CarrierCode = COALESCE(@cc, CarrierCode),
                   CarrierName = COALESCE(@cn, CarrierName),
                   TrackingNumber = COALESCE(@trk, TrackingNumber),
                   Barcode = COALESCE(@brk, Barcode),
                   LabelUrl = COALESCE(@lurl, LabelUrl),
                   LabelDataBase64 = COALESCE(@lb64, LabelDataBase64),
                   LabelMimeType = CASE WHEN @lb64 IS NOT NULL THEN 'application/pdf' ELSE LabelMimeType END,
                   LabelFetchedAt = CASE WHEN @lb64 IS NOT NULL THEN @at ELSE LabelFetchedAt END,
                   Status = @st,
                   RemoteStatus = @rst,
                   QuotedPrice = CASE WHEN @fp > 0 THEN @fp ELSE QuotedPrice END,
                   ConfirmedPrice = @cp,
                   ProviderError = NULL,
                   TrackingHistoryJson = @h,
                   UpdatedAt = @at
             WHERE Id = @id AND TenantId = @t AND Status = N'Taslak';
            """);
        var changed = await cmd.With("@cc", confirm.CarrierCode).With("@cn", confirm.CarrierName).With("@trk", confirm.TrackingNumber)
            .With("@brk", confirm.Barcode).With("@lurl", confirm.LabelUrl).WithMax("@lb64", labelB64)
            .With("@st", nextStatus).With("@rst", confirm.RemoteStatus).With("@fp", finalPrice).With("@cp", confirm.ConfirmedPrice)
            .WithMax("@h", JsonDefaults.Serialize(history)).With("@at", now).With("@id", id).With("@t", tenantId)
            .ExecuteNonQueryAsync(ct);

        // Aynı anda gelen ikinci onay gideri ikinci kez yazmaz.
        if (changed == 0) return await GetShipmentAsync(tenantId, id, ct);
        if (finalPrice > 0)
        {
            await RecordCargoLedgerEntryAsync(conn, tenantId, id, confirm.CarrierName ?? current.CarrierName,
                confirm.TrackingNumber ?? current.ExternalShipmentId, current.ReceiverName, finalPrice, actor, now, ct);
        }

        var confirmedView = await GetShipmentAsync(tenantId, id, ct);
        if (!string.IsNullOrWhiteSpace(confirmedView.TrackingNumber ?? confirmedView.Barcode))
        {
            await SendShipmentNotificationAsync(tenantId, id, null, null, force: false, ct);
            return await GetShipmentAsync(tenantId, id, ct);
        }

        return confirmedView;
    }

    public async Task<CargoShipmentView> CancelShipmentAsync(Guid tenantId, Guid id, string reason, string actor, CancellationToken ct)
    {
        var current = await GetShipmentAsync(tenantId, id, ct);
        if (current.Status is "Teslim Edildi" or "İptal Edildi")
            throw new ConflictException("CARGO_CANCEL_FORBIDDEN", $"'{current.Status}' durumundaki gönderi iptal edilemez.");

        string cancelNote;
        if (current.Aggregator == "Kargonomi" && !string.IsNullOrWhiteSpace(current.ExternalShipmentId))
        {
            var (tok, url) = await GetKargonomiCredentialsAsync(tenantId, ct);
            var res = await kargonomi.CancelShipmentAsync(tok, url, current.ExternalShipmentId, ct);
            if (!res.Succeeded && current.Status != "Taslak")
                throw new ProviderUnavailableException(res.ErrorMessage ?? "Kargonomi gönderisi uzak API'de iptal edilemedi.");
            cancelNote = res.Note;
        }
        else if (current.Aggregator == "Direct" && !string.IsNullOrWhiteSpace(current.ExternalShipmentId ?? current.TrackingNumber))
        {
            var (creds, url, acc) = await GetCarrierFullCredentialsAsync(tenantId, current.CarrierCode, ct);
            var res = await directCarriers.CancelShipmentAsync(current.CarrierCode, url, acc, creds.ApiKey, creds.ApiSecret,
                current.ExternalShipmentId ?? current.TrackingNumber!, ct);
            if (!res.Succeeded && current.Status != "Taslak")
                throw new ProviderUnavailableException(res.ErrorMessage ?? $"{current.CarrierName} uzak API iptali başarısız oldu.");
            cancelNote = res.Note;
        }
        else
        {
            cancelNote = "Taslak gönderi yerel olarak iptal edildi.";
        }

        return await ApplyCancellationAsync(tenantId, id, current, reason, actor, cancelNote, ct);
    }

    private async Task<CargoShipmentView> ApplyCancellationAsync(Guid tenantId, Guid id, CargoShipmentView current,
        string reason, string actor, string cancelNote, CancellationToken ct)
    {
        if (current.Status == "İptal Edildi") return current;
        if (current.Status == "Teslim Edildi")
            throw new ConflictException("CARGO_CANCEL_FORBIDDEN", "Teslim edilmiş gönderi iptal edilemez.");
        var now = clock.UtcNow;
        var cleanReason = string.IsNullOrWhiteSpace(reason) ? "Kullanıcı talebi" : reason.Trim();
        var history = current.History.Append(new CargoMovement(now, "İptal Edildi", current.ReceiverCity, $"{cancelNote} ({cleanReason})")).ToList();

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd = conn.Command("""
            UPDATE dbo.CargoShipments
               SET Status = N'İptal Edildi',
                   CancellationReason = @rsn,
                   TrackingHistoryJson = @h,
                   UpdatedAt = @at
             WHERE Id = @id AND TenantId = @t AND Status = @old;
            """, tx);
        var changed = await cmd.With("@old", current.Status).With("@rsn", cleanReason).WithMax("@h", JsonDefaults.Serialize(history)).With("@at", now).With("@id", id).With("@t", tenantId).ExecuteNonQueryAsync(ct);

        if (changed != 1)
            throw new ConflictException("CARGO_STATE_CHANGED", "Gönderinin durumu değişti. Yeniden yükleyin.");

        if (current.OrderId is { } oid)
        {
            await using var clearOrd = conn.Command("UPDATE dbo.Orders SET CargoShipmentId = NULL, FulfillmentStatus = 'Unfulfilled', UpdatedAt = @at WHERE Id = @oid AND TenantId = @t AND CargoShipmentId = @sid", tx);
            await clearOrd.With("@at", now).With("@oid", oid).With("@t", tenantId).With("@sid", id).ExecuteNonQueryAsync(ct);
        }

        var effectiveCost = current.ConfirmedPrice ?? current.QuotedPrice;
        if (current.Status != "Taslak" && effectiveCost > 0)
        {
            await using var rev = conn.Command("""
                INSERT dbo.CustomerLedgerEntries
                    (Id, TenantId, CustomerId, CustomerTaxId, CustomerTitle, EntryDate, Kind, ReferenceType, ReferenceId, Description, Debit, Credit, Currency, CreatedBy, CreatedAt)
                VALUES
                    (@lid, @t, NULL, NULL, @ct, @dt, 'KargoIptal', 'CargoShipment', @sid, @desc, 0, @cred, 'TRY', @by, @at);
                """, tx);
            await rev.With("@lid", Guid.CreateVersion7(now)).With("@t", tenantId).With("@ct", current.CarrierName)
                .With("@dt", TurkeyTime.ToTurkey(now).Date).With("@sid", current.TrackingNumber ?? id.ToString("N")[..10])
                .With("@desc", $"Kargo gönderi iptali iadesi ({current.TrackingNumber ?? id.ToString("N")[..10]} · {cleanReason})")
                .WithDecimal("@cred", effectiveCost).With("@by", actor).With("@at", now)
                .ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return await GetShipmentAsync(tenantId, id, ct);
    }

    public async Task<bool> HandleWebhookAsync(Guid tenantId, string? secretHeader, string payloadJson, CancellationToken ct)
    {
        var (creds, _) = await GetCarrierCredentialsAsync(tenantId, "Kargonomi", ct);
        var expected = creds.ApiSecret ?? creds.ApiKey;
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(secretHeader))
            return false;

        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected.Trim()));
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(secretHeader.Trim()));
        if (!CryptographicOperations.FixedTimeEquals(expectedHash, providedHash))
            return false;

        using var doc = JsonDocument.Parse(payloadJson);
        var root = doc.RootElement.TryGetProperty("shipment", out var inner) ? inner : doc.RootElement;
        var extId = root.TryGetProperty("id", out var idEl) ? idEl.ToString() : null;
        var track = root.TryGetProperty("tracking_code", out var tc) ? tc.GetString()
            : root.TryGetProperty("shipping_webservice_tracking_code", out var tc2) ? tc2.GetString() : null;
        var statusRaw = root.TryGetProperty("status_label", out var sl) ? sl.GetString()
            : root.TryGetProperty("status", out var st) ? st.GetString() : null;
        if (string.IsNullOrWhiteSpace(extId) && string.IsNullOrWhiteSpace(track)) return true;

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var find = conn.Command("SELECT TOP 1 Id FROM dbo.CargoShipments WHERE TenantId = @t AND ((@ext IS NOT NULL AND ExternalShipmentId = @ext) OR (@trk IS NOT NULL AND TrackingNumber = @trk))");
        find.With("@t", tenantId).With("@ext", extId).With("@trk", track);
        var idObj = await find.ExecuteScalarAsync(ct);
        if (idObj is Guid sid)
        {
            var mapped = KargonomiClient.NormalizeStatus(statusRaw);
            var existing = await GetShipmentAsync(tenantId, sid, ct);
            if (!string.IsNullOrWhiteSpace(track) && string.IsNullOrWhiteSpace(existing.TrackingNumber))
            {
                await using var updTrk = conn.Command("UPDATE dbo.CargoShipments SET TrackingNumber = @trk, UpdatedAt = @at WHERE Id = @id AND TenantId = @t");
                await updTrk.With("@trk", track.Trim()).With("@at", clock.UtcNow).With("@id", sid).With("@t", tenantId).ExecuteNonQueryAsync(ct);
                existing = await GetShipmentAsync(tenantId, sid, ct);
            }
            if (existing.Status == "İptal Edildi") return true;
            var last = existing.History.LastOrDefault();

            if (last is null || !string.Equals(last.Status, mapped, StringComparison.OrdinalIgnoreCase) || !string.Equals(last.Location, "Kargonomi Webhook", StringComparison.Ordinal))
            {
                await AdvanceStatusAsync(tenantId, sid, mapped, "Kargonomi Webhook", $"Webhook durum bildirimi: {statusRaw ?? mapped}", ct);
            }
            if (existing.NotificationSentAt is null && mapped != "İptal Edildi" && !string.IsNullOrWhiteSpace(existing.TrackingNumber ?? existing.Barcode))
            {
                await SendShipmentNotificationAsync(tenantId, sid, null, null, force: false, ct);
            }
        }
        return true;
    }

    public async Task<IReadOnlyList<CargoShipmentView>> ListShipmentsAsync(Guid tenantId, string? status, string? q, CancellationToken ct, int take = 250)
    {
        await catalog.GetAllAsync(ct);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT TOP (@take) * FROM dbo.CargoShipments
            WHERE TenantId = @t
              AND (@s IS NULL OR Status = @s)
              AND (@q IS NULL OR ReceiverName LIKE @q OR TrackingNumber LIKE @q OR Barcode LIKE @q OR CarrierName LIKE @q OR ExternalShipmentId LIKE @q)
            ORDER BY CreatedAt DESC, Id DESC
            """);
        cmd.With("@take", take).With("@t", tenantId).With("@s", string.IsNullOrWhiteSpace(status) ? null : status.Trim()).With("@q", SqlExtensions.LikePattern(q));
        var list = new List<CargoShipmentView>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadShipment(r));
        return list;
    }

    public async Task<CargoShipmentView> GetShipmentAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        await catalog.GetAllAsync(ct);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("SELECT * FROM dbo.CargoShipments WHERE Id = @id AND TenantId = @t");
        cmd.With("@id", id).With("@t", tenantId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new NotFoundException("Kargo gönderisi bulunamadı.");
        return ReadShipment(r);
    }

    public async Task<CargoShipmentView> AdvanceStatusAsync(Guid tenantId, Guid id, string nextStatus, string location, string description, CancellationToken ct)
    {
        var current = await GetShipmentAsync(tenantId, id, ct);
        var now = clock.UtcNow;
        if (nextStatus == "İptal Edildi")
            return await ApplyCancellationAsync(tenantId, id, current, description, location, "Gönderi hareketi", ct);
        if (current.Status == "İptal Edildi") return current;
        var history = current.History.Append(new CargoMovement(now, nextStatus, location, description)).ToList();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("UPDATE dbo.CargoShipments SET Status = @s, TrackingHistoryJson = @h, UpdatedAt = @at WHERE Id = @id AND TenantId = @t");
        await cmd.With("@s", nextStatus).WithMax("@h", JsonDefaults.Serialize(history)).With("@at", now).With("@id", id).With("@t", tenantId).ExecuteNonQueryAsync(ct);
        return await GetShipmentAsync(tenantId, id, ct);
    }

    public async Task<byte[]> GetLabelPdfAsync(Guid tenantId, Guid id, bool forceRefresh, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("SELECT LabelDataBase64, Aggregator, ExternalShipmentId, Status FROM dbo.CargoShipments WHERE Id = @id AND TenantId = @t");
        cmd.With("@id", id).With("@t", tenantId);
        string? b64; string aggregator; string? extId; string status;
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) throw new NotFoundException("Kargo gönderisi bulunamadı.");
            b64 = r.GetNullableString("LabelDataBase64");
            aggregator = r.Get<string>("Aggregator");
            extId = r.GetNullableString("ExternalShipmentId");
            status = r.Get<string>("Status");
        }

        if (!forceRefresh && !string.IsNullOrEmpty(b64))
        {
            var stored = Convert.FromBase64String(b64);
            if (KargonomiClient.IsValidPdfBytes(stored)) return stored;
        }

        if (status == "Taslak")
            throw new ConflictException("CARGO_LABEL_DRAFT", "Taslak durumundaki gönderi için etiket üretilemez. Önce gönderiyi ve kargo fiyatını onaylayın.");

        if (aggregator == "Kargonomi" && long.TryParse(extId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId) && numericId > 0)
        {
            var (tok, url) = await GetKargonomiCredentialsAsync(tenantId, ct);
            var fetched = await kargonomi.GetBarcodePdfAsync(tok ?? string.Empty, url, numericId, ct);
            if (!fetched.Succeeded || fetched.PdfBytes is null)
                throw new ProviderUnavailableException(fetched.ErrorMessage ?? "Kargonomi resmi PDF etiketi henüz hazır değil.");

            var now = clock.UtcNow;
            string? freshTrack = null;
            string? freshBarcode = null;
            try
            {
                var trkRes = await kargonomi.GetShipmentAsync(tok, url, extId!, ct);
                if (trkRes.Succeeded)
                {
                    freshTrack = trkRes.TrackingNumber;
                    freshBarcode = trkRes.Barcode;
                }
            }
            catch { }

            await using var upd = conn.Command("""
                UPDATE dbo.CargoShipments
                   SET LabelDataBase64 = @lb64,
                       LabelMimeType = 'application/pdf',
                       LabelFetchedAt = @at,
                       TrackingNumber = COALESCE(@trk, TrackingNumber),
                       Barcode = COALESCE(@brk, Barcode),
                       ProviderError = NULL,
                       UpdatedAt = @at
                 WHERE Id = @id AND TenantId = @t;
                """);
            await upd.WithMax("@lb64", Convert.ToBase64String(fetched.PdfBytes))
                .With("@trk", freshTrack).With("@brk", freshBarcode)
                .With("@at", now).With("@id", id).With("@t", tenantId).ExecuteNonQueryAsync(ct);

            var afterLabel = await GetShipmentAsync(tenantId, id, ct);
            if (afterLabel.NotificationSentAt is null && afterLabel.Status != "İptal Edildi" && !string.IsNullOrWhiteSpace(afterLabel.TrackingNumber ?? afterLabel.Barcode))
            {
                await SendShipmentNotificationAsync(tenantId, id, null, null, force: false, ct);
            }
            return fetched.PdfBytes;
        }

        throw new ConflictException("CARGO_LABEL_UNAVAILABLE", "Bu gönderi için taşıyıcı tarafından üretilmiş resmi PDF etiket mevcut değil.");
    }

    public async Task<IReadOnlyList<CargoReturnCodeView>> ListReturnCodesAsync(Guid tenantId, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("SELECT TOP (200) * FROM dbo.CargoReturnCodes WHERE TenantId = @t ORDER BY CreatedAt DESC");
        cmd.With("@t", tenantId);
        var list = new List<CargoReturnCodeView>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadReturnCode(r));
        return list;
    }

    public async Task<CargoReturnCodeView> GetReturnCodeAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("SELECT * FROM dbo.CargoReturnCodes WHERE Id = @id AND TenantId = @t");
        cmd.With("@id", id).With("@t", tenantId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new NotFoundException("İade kodu bulunamadı.");
        return ReadReturnCode(r);
    }

    public async Task<CargoReturnCodeView> CreateReturnCodeAsync(Guid tenantId, CreateCargoReturnCodeRequest req, string actor, CancellationToken ct)
    {
        if (await catalog.IsExcludedCarrierAsync(req.CarrierCode, ct))
            throw new ValidationFailedException("CARGO_CARRIER_EXCLUDED", $"'{req.CarrierCode}' kargo firması sistemden kaldırılmıştır.", []);

        await EnsureCarriersSeededAsync(tenantId, actor, syncCustomers: false, ct);
        if (!(await EnabledAsync(tenantId, ct)).Contains(req.CarrierCode))
            throw new ValidationFailedException("CARGO_DISABLED", "Etkin bir taşıyıcı seçin.", []);
        var carrierName = (await FindCarrierAsync(tenantId, req.CarrierCode, ct))?.BrandName ?? req.CarrierCode;
        var now = clock.UtcNow;
        var id = Guid.CreateVersion7(now);
        var prefix = req.CarrierCode[..Math.Min(3, req.CarrierCode.Length)].ToUpperInvariant();
        var code = $"IADE-{prefix}-{RandomNumberGenerator.GetInt32(100000, 999999)}";
        var expires = now.AddDays(Math.Clamp(req.ValidDays, 1, 90));

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            INSERT dbo.CargoReturnCodes
                (Id, TenantId, OrderId, ShipmentId, CarrierCode, CarrierName, ReturnCode, Reason, CustomerName, CustomerPhone, ExpiresAt, Status, CreatedBy, CreatedAt)
            VALUES (@id, @t, @oid, @sid, @cc, @cn, @rc, @rs, @cus, @tel, @exp, 'Active', @by, @at);
            SELECT * FROM dbo.CargoReturnCodes WHERE Id = @id;
            """);
        cmd.With("@id", id).With("@t", tenantId).With("@oid", req.OrderId).With("@sid", req.ShipmentId)
            .With("@cc", req.CarrierCode).With("@cn", carrierName).With("@rc", code).With("@rs", req.Reason?.Trim())
            .With("@cus", req.CustomerName.Trim()).With("@tel", req.CustomerPhone?.Trim()).With("@exp", expires)
            .With("@by", actor).With("@at", now);

        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return ReadReturnCode(r);
    }

    private async Task<CargoSenderInfo> ResolveSenderInfoAsync(Guid tenantId, string? name, string? phone, string? city, string? district, string? address, CancellationToken ct)
    {
        var tenant = await tenants.GetAsync(tenantId, ct);
        var p = tenant?.Profile;
        var resolvedName = !string.IsNullOrWhiteSpace(name) ? name.Trim() : (p?.Title ?? tenant?.Name ?? "Firma Gönderici");
        var resolvedPhone = !string.IsNullOrWhiteSpace(phone) ? phone.Trim() : p?.Phone;
        var resolvedCity = !string.IsNullOrWhiteSpace(city) ? city.Trim() : (string.IsNullOrWhiteSpace(p?.City) ? "İstanbul" : p!.City);
        var resolvedDistrict = !string.IsNullOrWhiteSpace(district) ? district.Trim() : p?.District;
        var resolvedAddress = !string.IsNullOrWhiteSpace(address) ? address.Trim()
            : (!string.IsNullOrWhiteSpace(p?.FullAddress) ? p!.FullAddress : $"{resolvedDistrict ?? "Merkez"} {resolvedCity}");

        return new CargoSenderInfo(resolvedName, resolvedPhone, resolvedCity, resolvedDistrict, resolvedAddress, p?.Email, p?.TaxId, p?.TaxOffice);
    }

    private static async Task RecordCargoLedgerEntryAsync(SqlConnection conn, Guid tenantId, Guid shipmentId, string carrierName, string trackingRef, string receiverName, decimal amount, string actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var led = conn.Command("""
            INSERT dbo.CustomerLedgerEntries
                (Id, TenantId, CustomerId, CustomerTaxId, CustomerTitle, EntryDate, Kind, ReferenceType, ReferenceId, Description, Debit, Credit, Currency, CreatedBy, CreatedAt)
            VALUES
                (@lid, @t, NULL, NULL, @ct, @dt, 'KargoGideri', 'CargoShipment', @sid, @desc, @deb, 0, 'TRY', @by, @at);
            """);
        await led.With("@lid", Guid.CreateVersion7(now)).With("@t", tenantId).With("@ct", carrierName)
            .With("@dt", TurkeyTime.ToTurkey(now).Date).With("@sid", trackingRef)
            .With("@desc", $"Kargo gönderi maliyeti ({trackingRef} · {receiverName})")
            .WithDecimal("@deb", amount).With("@by", actor).With("@at", now)
            .ExecuteNonQueryAsync(ct);
    }

    private static List<CargoMovement> AppendMovementIfChanged(IReadOnlyList<CargoMovement> existing, DateTimeOffset now, string status, string location, string description)
    {
        var list = existing.ToList();
        var last = list.LastOrDefault();
        if (last is not null && string.Equals(last.Status, status, StringComparison.OrdinalIgnoreCase) && string.Equals(last.Description, description, StringComparison.OrdinalIgnoreCase))
            return list;
        list.Add(new CargoMovement(now, status, location, description));
        return list;
    }

    private async Task<((string? ApiKey, string? ApiSecret) Creds, string? Url)> GetCarrierCredentialsAsync(Guid tenantId, string code, CancellationToken ct)
    {
        var (creds, url, _) = await GetCarrierFullCredentialsAsync(tenantId, code, ct);
        return (creds, url);
    }

    private async Task<((string? ApiKey, string? ApiSecret) Creds, string? Url, string? AccountCode)> GetCarrierFullCredentialsAsync(Guid tenantId, string code, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("SELECT ApiKeyProtected, ApiSecretProtected, ApiBaseUrl, AccountCode FROM dbo.CargoCarriers WHERE TenantId = @t AND Code = @c");
        cmd.With("@t", tenantId).With("@c", code);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return ((null, null), null, null);
        var protKey = r.GetNullableString("ApiKeyProtected");
        var protSec = r.GetNullableString("ApiSecretProtected");
        var url = r.GetNullableString("ApiBaseUrl");
        var acc = r.GetNullableString("AccountCode");

        string? key = null; string? sec = null;
        if (!string.IsNullOrEmpty(protKey)) { try { key = Protector.Unprotect(protKey); } catch (CryptographicException) { } }
        if (!string.IsNullOrEmpty(protSec)) { try { sec = Protector.Unprotect(protSec); } catch (CryptographicException) { } }
        return ((key, sec), url, acc);
    }

    public async Task<CargoNotificationResult> SendShipmentNotificationAsync(
        Guid tenantId,
        Guid id,
        string? explicitEmail,
        string? explicitPhone,
        bool force,
        CancellationToken ct)
    {
        var shipment = await GetShipmentAsync(tenantId, id, ct);
        if (!force && shipment.NotificationSentAt is not null)
            return new CargoNotificationResult(false, false, "Alıcı bildirimi daha önce gönderilmiş.");

        var trackingCode = !string.IsNullOrWhiteSpace(shipment.TrackingNumber)
            ? shipment.TrackingNumber
            : !string.IsNullOrWhiteSpace(shipment.Barcode) ? shipment.Barcode : shipment.ExternalShipmentId;
        var trackingUrl = shipment.TrackingUrl ?? await catalog.BuildTrackingUrlAsync(shipment.CarrierCode, trackingCode, ct);

        if (string.IsNullOrWhiteSpace(trackingCode))
            return new CargoNotificationResult(false, false, "Gönderi için henüz takip numarası veya barkod atanmadığı için bildirim gönderilemedi.");

        var senderName = string.IsNullOrWhiteSpace(shipment.SenderName) ? "Gönderici" : shipment.SenderName;
        var email = !string.IsNullOrWhiteSpace(explicitEmail) ? explicitEmail.Trim() : shipment.ReceiverEmail?.Trim();
        var phone = !string.IsNullOrWhiteSpace(explicitPhone) ? explicitPhone.Trim() : shipment.ReceiverPhone?.Trim();

        if (string.IsNullOrWhiteSpace(email) && shipment.OrderId is { } oid)
        {
            await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
            await using var cmd = conn.Command("SELECT CustomerEmail FROM dbo.Orders WHERE Id = @oid AND TenantId = @t");
            email = (await cmd.With("@oid", oid).With("@t", tenantId).ExecuteScalarAsync(ct)) as string;
        }

        var msgConfig = await messagingSettings.GetAsync(tenantId, ct);
        var notes = new List<string>();
        var smsSent = false;
        var emailSent = false;

        var smsCreds = messagingSettings.ResolveSms(msgConfig);
        var smsPhone = NetgsmClient.NormalizePhone(phone);
        if (smsCreds is null)
        {
            notes.Add("SMS gönderilmedi (Ayarlar > E-posta ve SMS bölümünde Netgsm aktif değil)");
        }
        else if (string.IsNullOrWhiteSpace(smsPhone))
        {
            notes.Add("SMS gönderilmedi (geçerli alıcı cep telefonu yok)");
        }
        else
        {
            try
            {
                var linkPart = !string.IsNullOrWhiteSpace(trackingUrl) ? $" Takip: {trackingUrl}" : string.Empty;
                var smsText = $"Sayin {shipment.ReceiverName}, {senderName} gonderiniz {shipment.CarrierName} ile hazirlandi. Takip No: {trackingCode}{linkPart}";
                await netgsm.SendAsync(smsCreds, smsPhone, smsText, ct);
                smsSent = true;
                notes.Add($"Alıcıya SMS gönderildi ({smsPhone})");
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Kargo SMS bildirimi gönderilemedi ({ShipmentId}).", shipment.Id);
                notes.Add($"SMS gönderilemedi: {ex.Message}");
            }
        }

        var smtpEndpoint = messagingSettings.ResolveSmtp(msgConfig);
        if (smtpEndpoint is null)
        {
            notes.Add("E-posta gönderilmedi (Ayarlar > E-posta ve SMS bölümünde SMTP aktif değil)");
        }
        else if (string.IsNullOrWhiteSpace(email) || !email.Contains('@', StringComparison.Ordinal))
        {
            notes.Add("E-posta gönderilmedi (alıcı e-posta adresi girilmemiş)");
        }
        else
        {
            try
            {
                var safeReceiver = WebUtility.HtmlEncode(shipment.ReceiverName);
                var safeSender = WebUtility.HtmlEncode(senderName);
                var safeCarrier = WebUtility.HtmlEncode(shipment.CarrierName);
                var safeTrack = WebUtility.HtmlEncode(trackingCode);
                var safeUrl = WebUtility.HtmlEncode(trackingUrl ?? string.Empty);
                var safeAddr = WebUtility.HtmlEncode($"{shipment.ReceiverAddress} {shipment.ReceiverDistrict} {shipment.ReceiverCity}".Trim());

                var subject = $"Kargonuz Hazırlandı | {shipment.CarrierName} ({trackingCode})";
                var textLink = !string.IsNullOrWhiteSpace(trackingUrl) ? $"\nTakip Linki: {trackingUrl}" : string.Empty;
                var text = $"Sayın {shipment.ReceiverName},\n\n{senderName} tarafından oluşturulan gönderiniz {shipment.CarrierName} ile kargoya hazırlandı.\n\nTakip Numarası: {trackingCode}{textLink}\nTeslimat Adresi: {shipment.ReceiverAddress} {shipment.ReceiverDistrict} {shipment.ReceiverCity}\n";
                var btnHtml = !string.IsNullOrWhiteSpace(trackingUrl)
                    ? $"""<p style="margin:20px 0;"><a href="{safeUrl}" style="display:inline-block;background:#1c3934;color:#ffffff;text-decoration:none;padding:10px 18px;border-radius:8px;font-weight:600;">Kargomu Takip Et</a></p><p style="font-size:12px;color:#64748b;">Bağlantı açılmazsa: <a href="{safeUrl}">{safeUrl}</a></p>"""
                    : string.Empty;
                var html = $"""
                    <div style="font-family:system-ui,-apple-system,sans-serif;max-width:560px;margin:0 auto;padding:24px;color:#1f2937;border:1px solid #e5e7eb;border-radius:12px;">
                      <h2 style="margin:0 0 12px;color:#1c3934;">Kargonuz Hazırlandı</h2>
                      <p>Sayın <strong>{safeReceiver}</strong>,</p>
                      <p><strong>{safeSender}</strong> tarafından oluşturulan gönderiniz <strong>{safeCarrier}</strong> ile kargoya hazırlandı.</p>
                      <div style="background:#f8fafc;border:1px solid #e2e8f0;border-radius:8px;padding:14px;margin:16px 0;">
                        <div><strong>Kargo Firması:</strong> {safeCarrier}</div>
                        <div><strong>Takip Numarası:</strong> <span style="font-family:monospace;">{safeTrack}</span></div>
                        <div><strong>Teslimat Adresi:</strong> {safeAddr}</div>
                      </div>
                      {btnHtml}
                    </div>
                    """;
                await smtpMailer.SendAsync(smtpEndpoint, new MailMessageData(email, shipment.ReceiverName, subject, html, text, []), clock.UtcNow, ct);
                emailSent = true;
                notes.Add($"Alıcıya e-posta gönderildi ({email})");
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Kargo e-posta bildirimi gönderilemedi ({ShipmentId}).", shipment.Id);
                notes.Add($"E-posta gönderilemedi: {ex.Message}");
            }
        }

        var summary = string.Join(" | ", notes);
        if (smsSent || emailSent)
        {
            var now = clock.UtcNow;
            await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
            await using var mark = conn.Command("UPDATE dbo.CargoShipments SET NotificationSentAt = @at, ReceiverEmail = COALESCE(@re, ReceiverEmail), UpdatedAt = @at WHERE Id = @id AND TenantId = @t");
            await mark.With("@at", now).With("@re", string.IsNullOrWhiteSpace(email) ? null : email).With("@id", id).With("@t", tenantId).ExecuteNonQueryAsync(ct);
        }

        if (notes.Count > 0)
        {
            await AdvanceStatusAsync(tenantId, shipment.Id, shipment.Status, "Bildirim Sistemi", summary, ct);
        }

        return new CargoNotificationResult(smsSent, emailSent, summary);
    }

    private async Task<CargoCarrierSettings> GetCarrierSettingsAsync(Guid tenantId, string code, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("SELECT SettingsJson FROM dbo.CargoCarriers WHERE TenantId = @t AND Code = @c");
        cmd.With("@t", tenantId).With("@c", code);
        var json = await cmd.ExecuteScalarAsync(ct) as string;
        if (string.IsNullOrWhiteSpace(json)) return new CargoCarrierSettings();
        try { return JsonDefaults.Deserialize<CargoCarrierSettings>(json) ?? new CargoCarrierSettings(); }
        catch { return new CargoCarrierSettings(); }
    }

    private async Task<(string? Token, string? Url)> GetKargonomiCredentialsAsync(Guid tenantId, CancellationToken ct)
    {
        var (creds, url) = await GetCarrierCredentialsAsync(tenantId, "Kargonomi", ct);
        return (creds.ApiKey, url);
    }

    private static async Task<IReadOnlyList<CargoCarrierView>> ReadCarriersAsync(SqlConnection conn, Guid tenantId, CancellationToken ct)
    {
        await using var cmd = conn.Command("SELECT * FROM dbo.CargoCarriers WHERE TenantId = @t ORDER BY IsDefault DESC, IsAggregator DESC, BrandName");
        cmd.With("@t", tenantId);
        var list = new List<CargoCarrierView>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var sj = HasCol(r, "SettingsJson") ? r.GetNullableString("SettingsJson") : null;
            CargoCarrierSettings? parsedSettings = null;
            if (!string.IsNullOrWhiteSpace(sj))
            {
                try { parsedSettings = JsonDefaults.Deserialize<CargoCarrierSettings>(sj); } catch { }
            }
            list.Add(new CargoCarrierView(
                r.Get<Guid>("Id"),
                r.Get<string>("Code"),
                r.Get<string>("BrandName"),
                r.Get<string>("LegalTitle"),
                r.GetNullableString("TaxOffice"),
                r.GetNullableString("TaxId"),
                r.GetNullableString("Website"),
                r.Get<bool>("IsAggregator"),
                r.Get<bool>("IsEnabled"),
                r.Get<bool>("IsDefault"),
                r.GetNullableString("ApiBaseUrl"),
                r.GetNullableString("AccountCode"),
                !string.IsNullOrEmpty(r.GetNullableString("ApiKeyProtected")) || !string.IsNullOrEmpty(r.GetNullableString("AccountCode")),
                r.GetNullableGuid("SyncedCustomerId"),
                r.Get<DateTimeOffset>("UpdatedAt"),
                parsedSettings ?? new CargoCarrierSettings()));
        }
        return list;
    }

    private CargoShipmentView ReadShipment(SqlDataReader r)
    {
        var carrierCode = r.Get<string>("CarrierCode");
        var trackingNumber = r.GetNullableString("TrackingNumber");
        return new(
            r.Get<Guid>("Id"),
            r.GetNullableGuid("OrderId"),
            r.GetNullableGuid("InvoiceId"),
            carrierCode,
            r.Get<string>("CarrierName"),
            r.Get<string>("Aggregator"),
            r.GetNullableString("ExternalShipmentId"),
            trackingNumber,
            r.GetNullableString("Barcode"),
            r.Get<string>("LabelFormat"),
            r.GetNullableString("LabelUrl"),
            !string.IsNullOrEmpty(r.GetNullableString("LabelDataBase64")),
            r.Get<string>("Status"),
            r.Get<string>("ReceiverName"),
            r.GetNullableString("ReceiverPhone"),
            r.Get<string>("ReceiverCity"),
            r.GetNullableString("ReceiverDistrict"),
            r.Get<string>("ReceiverAddress"),
            r.Get<decimal>("WeightKg"),
            r.Get<decimal>("Desi"),
            r.Get<int>("PackageCount"),
            r.Get<decimal>("QuotedPrice"),
            r.Get<string>("Currency"),
            string.IsNullOrWhiteSpace(r.GetNullableString("QuotesJson")) ? [] : JsonDefaults.Deserialize<List<CargoQuote>>(r.Get<string>("QuotesJson")),
            string.IsNullOrWhiteSpace(r.GetNullableString("TrackingHistoryJson")) ? [] : JsonDefaults.Deserialize<List<CargoMovement>>(r.Get<string>("TrackingHistoryJson")),
            r.Get<string>("CreatedBy"),
            r.Get<DateTimeOffset>("CreatedAt"),
            r.Get<DateTimeOffset>("UpdatedAt"),
            HasCol(r, "SenderName") ? r.GetNullableString("SenderName") : null,
            HasCol(r, "SenderPhone") ? r.GetNullableString("SenderPhone") : null,
            HasCol(r, "SenderCity") ? r.GetNullableString("SenderCity") : null,
            HasCol(r, "SenderDistrict") ? r.GetNullableString("SenderDistrict") : null,
            HasCol(r, "SenderAddress") ? r.GetNullableString("SenderAddress") : null,
            HasCol(r, "ConfirmedPrice") ? ReadNullableDecimal(r, "ConfirmedPrice") : null,
            HasCol(r, "ActualCost") ? ReadNullableDecimal(r, "ActualCost") : null,
            HasCol(r, "CancellationReason") ? r.GetNullableString("CancellationReason") : null,
            HasCol(r, "ProviderError") ? r.GetNullableString("ProviderError") : null,
            HasCol(r, "LabelMimeType") ? r.GetNullableString("LabelMimeType") : null,
            HasCol(r, "LabelFetchedAt") ? r.GetNullableDateTimeOffset("LabelFetchedAt") : null,
            HasCol(r, "RemoteStatus") ? r.GetNullableString("RemoteStatus") : null,
            catalog.BuildTrackingUrlCached(carrierCode, trackingNumber ?? r.GetNullableString("Barcode")),
            HasCol(r, "ReceiverEmail") ? r.GetNullableString("ReceiverEmail") : null,
            HasCol(r, "NotificationSentAt") ? r.GetNullableDateTimeOffset("NotificationSentAt") : null);
    }

    private static CargoReturnCodeView ReadReturnCode(SqlDataReader r) => new(
        r.Get<Guid>("Id"),
        r.GetNullableGuid("OrderId"),
        r.GetNullableGuid("ShipmentId"),
        r.Get<string>("CarrierCode"),
        r.Get<string>("CarrierName"),
        r.Get<string>("ReturnCode"),
        r.GetNullableString("Reason"),
        r.Get<string>("CustomerName"),
        r.GetNullableString("CustomerPhone"),
        r.Get<DateTimeOffset>("ExpiresAt"),
        r.Get<string>("Status"),
        r.Get<string>("CreatedBy"),
        r.Get<DateTimeOffset>("CreatedAt"));

    private static decimal? ReadNullableDecimal(SqlDataReader r, string col)
    {
        var ord = r.GetOrdinal(col);
        return r.IsDBNull(ord) ? null : r.GetDecimal(ord);
    }

    private static bool HasCol(SqlDataReader r, string col)
    {
        for (var i = 0; i < r.FieldCount; i++)
            if (string.Equals(r.GetName(i), col, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
