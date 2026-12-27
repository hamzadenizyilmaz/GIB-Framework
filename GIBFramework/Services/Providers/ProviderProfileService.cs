using System.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using GIBFramework.Base.Extensions;
using GIBFramework.DAL;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.GibPortal;
using GIBFramework.Infrastructure.Providers;
using GIBFramework.Models.Audit;

namespace GIBFramework.Services.Providers;

public sealed record ApiProviderProfileView(
    Guid Id,
    Guid TenantId,
    string? OwnerUserId,
    bool IsPersonal,
    string Name,
    string Provider,
    string Channel,
    string Environment,
    string ContractVersion,
    string? AccountCode,
    bool HasSecret,
    string? TaxId,
    string? SenderAlias,
    string? ReceiverAlias,
    string? SeriesPrefix,
    string? EndpointBaseUrl,
    ProviderCapabilities Capabilities,
    bool IsDefault,
    bool IsActive,
    DateTimeOffset? LastVerifiedAt,
    string? LastVerificationStatus,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record SaveApiProviderProfileRequest(
    string Name,
    string Provider,
    string Channel,
    string Environment,
    string? ContractVersion,
    string? AccountCode,
    string? Secret,
    bool ClearSecret,
    bool IsPersonal,
    string? TaxId,
    string? SenderAlias,
    string? ReceiverAlias,
    string? SeriesPrefix,
    string? EndpointBaseUrl,
    bool IsDefault,
    bool IsActive,
    DateTimeOffset? ExpectedUpdatedAt = null);

public sealed record ProviderProfileTestResult(
    Guid ProfileId,
    bool Success,
    string Provider,
    string Environment,
    string? EndpointHost,
    string? ErrorCode,
    string Message,
    long DurationMs,
    DateTimeOffset TestedAtUtc,
    ProviderCapabilities Capabilities);

public sealed class ProviderProfileService(
    SqlConnectionFactory connections,
    ITenantRepository tenants,
    IDataProtectionProvider dataProtection,
    GibDirectSoapClient gibDirect,
    ProviderOptions providerOptions,
    IAuditTrail audit,
    ITenantContext context,
    IClock clock)
{
    private readonly IDataProtector _protector = dataProtection.CreateProtector("GIBFramework.ProviderProfile.Secret.v1");

    private const string EFaturaDirect = "GibDirectEFatura";
    private const string EArsivDirect = "GibDirectEArsiv";

    /// <summary>
    /// Yeni profil açılabilen bağlantılar. Yalnız GİB'in yayımladığı sözleşmelerde bulunan ve bu uygulamada
    /// uçtan uca çalışan yetenekler "true" yazılır.
    /// </summary>
    public static IReadOnlyList<ProviderCapabilities> Catalog { get; } =
    [
        new(EFaturaDirect, "DirectIntegration", "SOAP 1.2 + MTOM (EFatura WSDL)", "Ek-3 v1.4",
            CanLookupTaxpayer: false, CanSendEFatura: true, CanSendEArsiv: false,
            CanListOutgoing: false, CanListIncoming: false, CanDownloadPdf: false, CanDownloadXml: false,
            CanSendCommercialResponse: false, CanCancelEArsiv: false, CanQueryEArchiveReport: false,
            SupportsConnectionTest: true, RequiresLocalSmartCard: true,
            SupportedEnvironments: ["Test", "Production"],
            Notes: "e-Fatura zarfı gönderimi ve zarf durum sorgusu. GİB doğrudan entegrasyon onayı, Ek-3 test kabulü, statik IP ve mali mühür gerekir. Gelen belgeler GİB tarafından mükellefin kendi sunucusuna iletilir; bu uygulamada alıcı sunucu bulunmaz."),
        new(EArsivDirect, "DirectIntegration", "SOAP 1.2 + WS-Security (EArsivWs WSDL)", "Teknik Kılavuz v1.19 / Paket v1.21",
            CanLookupTaxpayer: false, CanSendEFatura: false, CanSendEArsiv: true,
            CanListOutgoing: false, CanListIncoming: false, CanDownloadPdf: false, CanDownloadXml: false,
            CanSendCommercialResponse: false, CanCancelEArsiv: true, CanQueryEArchiveReport: true,
            SupportsConnectionTest: true, RequiresLocalSmartCard: true,
            SupportedEnvironments: ["Test", "Production"],
            Notes: "e-Arşiv faturaları burada düzenlenip imzalanır; faturalar, iptaller ve itirazlar GİB'e zaman damgalı günlük raporla bildirilir. GİB e-Arşiv izni, statik IP, mali mühür ve zaman damgası hizmeti gerekir."),
        new("Sandbox", "LocalTestHarness", "InProcess", "1.0",
            CanLookupTaxpayer: true, CanSendEFatura: true, CanSendEArsiv: true,
            CanListOutgoing: false, CanListIncoming: false, CanDownloadPdf: false, CanDownloadXml: false,
            CanSendCommercialResponse: false, CanCancelEArsiv: true, CanQueryEArchiveReport: false,
            SupportsConnectionTest: true, RequiresLocalSmartCard: false,
            SupportedEnvironments: ["Test"],
            Notes: "Yalnız yerel geliştirme simülatörü. GİB'e bağlanmaz; sonuçları GİB teslimi veya kabulü değildir ve canlı ortamda kullanılamaz."),
    ];

    /// <summary>Katalogda olmayan (eski portal otomasyonu veya özel entegratör) kayıtlar silinmez, yeteneksiz görünür.</summary>
    public static ProviderCapabilities ResolveCapabilities(string provider) =>
        Catalog.FirstOrDefault(c => string.Equals(c.Provider, provider, StringComparison.OrdinalIgnoreCase))
        ?? new(provider, "Unsupported", "-", "-",
            CanLookupTaxpayer: false, CanSendEFatura: false, CanSendEArsiv: false,
            CanListOutgoing: false, CanListIncoming: false, CanDownloadPdf: false, CanDownloadXml: false,
            CanSendCommercialResponse: false, CanCancelEArsiv: false, CanQueryEArchiveReport: false,
            SupportsConnectionTest: false, RequiresLocalSmartCard: false, SupportedEnvironments: [],
            Notes: PortalAutomationPolicy.Explanation);

    public async Task<IReadOnlyList<ApiProviderProfileView>> ListAsync(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT Id, TenantId, OwnerUserId, Name, Provider, Channel, Environment, ContractVersion,
                   AccountCode, SecretProtected, TaxId, SenderAlias, ReceiverAlias, SeriesPrefix,
                   EndpointBaseUrl, IsDefault, IsActive, LastVerifiedAt, LastVerificationStatus,
                   CreatedBy, CreatedAt, UpdatedAt
            FROM dbo.ApiProviderProfiles
            WHERE TenantId = @t AND (OwnerUserId IS NULL OR OwnerUserId = @u)
            ORDER BY IsDefault DESC, IsActive DESC, Name ASC;
            """).With("@t", tenantId).With("@u", userId);

        var list = new List<ApiProviderProfileView>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(ReadView(reader));
        }
        return list;
    }

    public async Task<ApiProviderProfileView> GetAsync(Guid id, CancellationToken ct)
    {
        var (view, _) = await LoadInternalAsync(id, ct);
        return view;
    }

    public async Task<ApiProviderProfileView> CreateAsync(SaveApiProviderProfileRequest request, CancellationToken ct)
    {
        ValidateRequest(request);
        var tenantId = context.RequireTenant();
        var actor = context.RequireUser();
        var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");
        var now = clock.UtcNow;
        var id = Guid.CreateVersion7(now);
        var owner = request.IsPersonal ? actor : null;
        var endpoint = NormalizeEndpoint(request.Provider, request.Environment, request.EndpointBaseUrl);
        var secretProtected = string.IsNullOrEmpty(request.Secret) ? null : _protector.Protect(request.Secret);
        var caps = ResolveCapabilities(request.Provider);

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        if (request.IsDefault)
        {
            await ClearDefaultsAsync(scope, tenantId, owner, ResolveCapabilities(request.Provider).Provider, request.Environment, ct);
        }

        await using var cmd = scope.Connection.Command("""
            INSERT INTO dbo.ApiProviderProfiles (
                Id, TenantId, OwnerUserId, Name, Provider, Channel, Environment, ContractVersion,
                AccountCode, SecretProtected, TaxId, SenderAlias, ReceiverAlias, SeriesPrefix,
                EndpointBaseUrl, CapabilitiesJson, IsDefault, IsActive, LastVerifiedAt, LastVerificationStatus,
                CreatedBy, CreatedAt, UpdatedAt)
            VALUES (
                @id, @t, @owner, @name, @prov, @chan, @env, @ver,
                @acc, @sec, @tax, @gb, @pk, @pref,
                @ep, @caps, @def, @act, NULL, N'Doğrulanmadı',
                @by, @now, @now);
            """, scope.Transaction);
        cmd.With("@id", id).With("@t", tenantId).With("@owner", owner)
            .With("@name", request.Name.Trim()).With("@prov", caps.Provider)
            .With("@chan", request.Channel.Trim()).With("@env", request.Environment.Trim())
            .With("@ver", string.IsNullOrWhiteSpace(request.ContractVersion) ? caps.ContractVersion : request.ContractVersion.Trim())
            .With("@acc", NullIfBlank(request.AccountCode))
            .With("@sec", secretProtected)
            .With("@tax", NullIfBlank(request.TaxId) ?? tenant.Profile.TaxId)
            .With("@gb", NullIfBlank(request.SenderAlias))
            .With("@pk", NullIfBlank(request.ReceiverAlias))
            .With("@pref", NullIfBlank(request.SeriesPrefix)?.ToUpperInvariant())
            .With("@ep", endpoint)
            .With("@caps", JsonDefaults.Serialize(caps))
            .With("@def", request.IsDefault).With("@act", request.IsActive)
            .With("@by", actor).With("@now", now);
        await cmd.ExecuteNonQueryAsync(ct);

        await audit.AppendAsync(new AuditEntry("PROVIDER_PROFILE_CREATED", "ApiProviderProfile", id.ToString(), Data: new
        {
            request.Name,
            caps.Provider,
            request.Channel,
            request.Environment,
            request.IsPersonal,
            Endpoint = endpoint,
        }), scope, ct);
        await scope.Transaction.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<ApiProviderProfileView> UpdateAsync(Guid id, SaveApiProviderProfileRequest request, CancellationToken ct)
    {
        ValidateRequest(request);
        if (request.Secret is { Length: > 0 } entered && entered.All(c => c is '*' or '•' or '●'))
        {
            throw new ValidationFailedException("PROFILE_SECRET_REQUIRED", "Maskeli yer tutucu parola olarak kaydedilemez; alanı boş bırakın veya yeni parolayı yazın.", []);
        }

        var tenantId = context.RequireTenant();
        var actor = context.RequireUser();
        var (existing, existingSecretProtected) = await LoadInternalAsync(id, ct);
        var endpoint = NormalizeEndpoint(request.Provider, request.Environment, request.EndpointBaseUrl);

        // Host/ortam değişiminde eski sır yeni adrese otomatik taşınmaz (Section 8).
        var hostChanged = !string.Equals(ExtractHost(existing.EndpointBaseUrl), ExtractHost(endpoint), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(existing.Environment, request.Environment, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(existing.Provider, request.Provider, StringComparison.OrdinalIgnoreCase);

        if (hostChanged && existing.HasSecret && string.IsNullOrEmpty(request.Secret) && !request.ClearSecret)
        {
            throw new ValidationFailedException(
                "PROFILE_HOST_SECRET_RESET_REQUIRED",
                "Sağlayıcı, ortam veya endpoint adresi değiştirildiğinde mevcut parola/anahtar otomatik taşınmaz; lütfen yeni sırrı girin veya açıkça temizleyin (GIBF-CFG-002).",
                []);
        }

        string? nextSecretProtected = request.ClearSecret
            ? null
            : !string.IsNullOrEmpty(request.Secret)
                ? _protector.Protect(request.Secret)
                : existingSecretProtected;

        var resetVerification = hostChanged
            || !string.Equals(existing.AccountCode, NullIfBlank(request.AccountCode), StringComparison.Ordinal)
            || !string.IsNullOrEmpty(request.Secret)
            || request.ClearSecret;

        var owner = request.IsPersonal ? (existing.OwnerUserId ?? actor) : null;
        var caps = ResolveCapabilities(request.Provider);
        var now = clock.UtcNow;

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        if (hostChanged || !request.IsActive)
        {
            await EnsureNotInUseAsync(scope, tenantId, id, ct);
        }

        if (request.IsDefault)
        {
            await ClearDefaultsAsync(scope, tenantId, owner, ResolveCapabilities(request.Provider).Provider, request.Environment, ct);
        }

        await using var cmd = scope.Connection.Command("""
            UPDATE dbo.ApiProviderProfiles
            SET OwnerUserId = @owner, Name = @name, Provider = @prov, Channel = @chan, Environment = @env,
                ContractVersion = @ver, AccountCode = @acc, SecretProtected = @sec, TaxId = @tax,
                SenderAlias = @gb, ReceiverAlias = @pk, SeriesPrefix = @pref, EndpointBaseUrl = @ep,
                CapabilitiesJson = @caps, IsDefault = @def, IsActive = @act,
                LastVerifiedAt = CASE WHEN @resetVer = 1 THEN NULL ELSE LastVerifiedAt END,
                LastVerificationStatus = CASE WHEN @resetVer = 1 THEN N'Yeniden doğrulama gerekli' ELSE LastVerificationStatus END,
                UpdatedAt = @now
            WHERE Id = @id AND TenantId = @t AND UpdatedAt = @expected;
            """, scope.Transaction);
        cmd.With("@id", id).With("@t", tenantId).With("@owner", owner)
            .With("@name", request.Name.Trim()).With("@prov", caps.Provider)
            .With("@chan", request.Channel.Trim()).With("@env", request.Environment.Trim())
            .With("@ver", string.IsNullOrWhiteSpace(request.ContractVersion) ? caps.ContractVersion : request.ContractVersion.Trim())
            .With("@acc", NullIfBlank(request.AccountCode))
            .With("@sec", nextSecretProtected)
            .With("@tax", NullIfBlank(request.TaxId))
            .With("@gb", NullIfBlank(request.SenderAlias))
            .With("@pk", NullIfBlank(request.ReceiverAlias))
            .With("@pref", NullIfBlank(request.SeriesPrefix)?.ToUpperInvariant())
            .With("@ep", endpoint)
            .With("@caps", JsonDefaults.Serialize(caps))
            .With("@def", request.IsDefault).With("@act", request.IsActive)
            .With("@resetVer", resetVerification).With("@now", now)
            .With("@expected", request.ExpectedUpdatedAt ?? existing.UpdatedAt);
        if (await cmd.ExecuteNonQueryAsync(ct) == 0)
        {
            throw new ConflictException("PROFILE_CONCURRENCY", "Bağlantı profili siz düzenlerken değişti. Listeyi yenileyip tekrar deneyin.");
        }

        await audit.AppendAsync(new AuditEntry("PROVIDER_PROFILE_UPDATED", "ApiProviderProfile", id.ToString(), Data: new
        {
            request.Name,
            caps.Provider,
            request.Environment,
            SecretUpdated = !string.IsNullOrEmpty(request.Secret),
            request.ClearSecret,
            HostChanged = hostChanged,
        }), scope, ct);
        await scope.Transaction.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        _ = await LoadInternalAsync(id, ct);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        await EnsureNotInUseAsync(scope, tenantId, id, ct);
        await using var cmd = scope.Connection.Command("DELETE FROM dbo.ApiProviderProfiles WHERE Id = @id AND TenantId = @t;", scope.Transaction)
            .With("@id", id).With("@t", tenantId);
        await cmd.ExecuteNonQueryAsync(ct);
        await audit.AppendAsync(new AuditEntry("PROVIDER_PROFILE_DELETED", "ApiProviderProfile", id.ToString()), scope, ct);
        await scope.Transaction.CommitAsync(ct);
    }

    public async Task<ApiProviderProfileView> SetDefaultAsync(Guid id, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var (existing, _) = await LoadInternalAsync(id, ct);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        await ClearDefaultsAsync(scope, tenantId, existing.OwnerUserId, existing.Provider, existing.Environment, ct);
        await using var cmd = scope.Connection.Command("UPDATE dbo.ApiProviderProfiles SET IsDefault = 1, UpdatedAt = @now WHERE Id = @id AND TenantId = @t;", scope.Transaction)
            .With("@id", id).With("@t", tenantId).With("@now", clock.UtcNow);
        await cmd.ExecuteNonQueryAsync(ct);
        await scope.Transaction.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<ProviderProfileTestResult> TestConnectionAsync(Guid id, CancellationToken ct)
    {
        var (profile, _) = await LoadInternalAsync(id, ct);
        var env = Enum.TryParse<GibPortalEnvironment>(profile.Environment, true, out var parsedEnv)
            ? parsedEnv
            : GibPortalEnvironment.Test;
        var caps = ResolveCapabilities(profile.Provider);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var now = clock.UtcNow;

        bool ok;
        string? errCode = null;
        string msg;
        string? host = ExtractHost(profile.EndpointBaseUrl);

        if (string.Equals(profile.Provider, "Sandbox", StringComparison.OrdinalIgnoreCase))
        {
            ok = env == GibPortalEnvironment.Test;
            errCode = ok ? null : "PROFILE_ENVIRONMENT_MISMATCH";
            msg = ok
                ? "Yerel test simülatörü hazır (gerçek GİB gönderimi veya kabulü yerine geçmez)."
                : "Yerel test simülatörü yalnızca Test ortamında kullanılabilir.";
        }
        else if (string.Equals(profile.Provider, "GibDirectEFatura", StringComparison.OrdinalIgnoreCase)
            || string.Equals(profile.Provider, "GibDirectEArsiv", StringComparison.OrdinalIgnoreCase))
        {
            if (!providerOptions.GibDirectEnabled)
            {
                ok = false;
                errCode = "GIB_DIRECT_NOT_ENABLED";
                msg = "Resmî GİB doğrudan entegrasyonu bu sunucuda kapalı (Providers:GibDirectEnabled=false). GİB'e istek gönderilmedi.";
            }
            else
            {
                try
                {
                    if (string.Equals(profile.Provider, "GibDirectEArsiv", StringComparison.OrdinalIgnoreCase))
                    {
                        var probe = await gibDirect.GetBatchStatusAsync(env, "00000000-0000-0000-0000-000000000000", profile.EndpointBaseUrl, ct);
                        ok = probe.FaultCode is null && probe.DurumKodu >= 0;
                        errCode = ok ? null : "GIB_DIRECT_SOAP_FAULT";
                        msg = ok
                            ? $"GİB e-Arşiv Doğrudan Entegrasyon SOAP 1.2 erişimi doğrulandı (durumKodu={probe.DurumKodu})."
                            : $"GİB e-Arşiv SOAP Fault ({probe.FaultCode}): {probe.FaultMessage}";
                    }
                    else
                    {
                        var probe = await gibDirect.GetApplicationResponseAsync(env, "00000000-0000-0000-0000-000000000000", profile.EndpointBaseUrl, ct);
                        ok = probe.Found || probe.FaultCode is 2004; // 2004: servis yanıt verdi, sorgulanan boş zarf kimliği yok
                        errCode = ok ? null : "GIB_DIRECT_SOAP_FAULT";
                        msg = ok
                            ? $"GİB e-Fatura Doğrudan Entegrasyon SOAP 1.2 erişimi doğrulandı ({host})."
                            : $"GİB e-Fatura SOAP Fault ({probe.FaultCode}): {probe.FaultMessage}";
                    }
                }
                catch (ProviderUnavailableException ex)
                {
                    ok = false;
                    errCode = "PROVIDER_UNAVAILABLE";
                    msg = ex.Message;
                }
                catch (DomainException ex)
                {
                    ok = false;
                    errCode = ex.Code;
                    msg = ex.Message;
                }
            }
        }
        else
        {
            ok = false;
            errCode = profile.Provider.StartsWith("GibPortal", StringComparison.OrdinalIgnoreCase)
                ? PortalAutomationPolicy.Code : "PROVIDER_OPERATION_UNSUPPORTED";
            msg = caps.Notes;
        }

        var statusText = ok ? "Başarılı" : $"Başarısız ({errCode ?? "ERROR"})";
        await using var conn = await connections.OpenForTenantAsync(profile.TenantId, ct);
        await using var cmd = conn.Command("""
            UPDATE dbo.ApiProviderProfiles
            SET LastVerifiedAt = @now, LastVerificationStatus = @st, UpdatedAt = @now
            WHERE Id = @id AND TenantId = @t;
            """).With("@id", profile.Id).With("@t", profile.TenantId).With("@now", now).With("@st", statusText);
        await cmd.ExecuteNonQueryAsync(ct);

        await audit.AppendAsync(new AuditEntry("PROVIDER_PROFILE_TESTED", "ApiProviderProfile", profile.Id.ToString(), ok ? "Success" : "Failure",
            new { profile.Provider, profile.Environment, host, errCode }, ok ? null : msg), null, ct);

        return new ProviderProfileTestResult(profile.Id, ok, profile.Provider, profile.Environment, host, errCode, msg, sw.ElapsedMilliseconds, now, caps);
    }

    /// <summary>
    /// Sonucu henüz kesinleşmemiş belge bu bağlantıyla gönderildiyse profil silinemez, kapatılamaz veya başka ortama
    /// taşınamaz. Belge kendi bağlantı bilgisini de taşıdığı için ad/etiket gibi değişiklikler serbesttir.
    /// </summary>
    private static async Task EnsureNotInUseAsync(DbScope scope, Guid tenantId, Guid profileId, CancellationToken ct)
    {
        await using var cmd = scope.Connection.Command("""
            SELECT COUNT(*) FROM dbo.Invoices
             WHERE TenantId = @t AND Status IN (N'Transmitting', N'InDoubt', N'Sent', N'Acknowledged')
               AND JSON_VALUE(GibConnectionJson, '$.profileId') = @profile;
            """, scope.Transaction).With("@t", tenantId).With("@profile", profileId.ToString("D"));
        var open = (int)(await cmd.ExecuteScalarAsync(ct))!;
        if (open > 0)
        {
            throw new ConflictException("PROFILE_IN_USE", $"Bu bağlantıyla gönderilmiş ve sonucu beklenen {open} belge var. Belgeler sonuçlanınca tekrar deneyin.");
        }

        await using var reports = scope.Connection.Command("""
            SELECT COUNT(*) FROM dbo.EArchiveReports
             WHERE TenantId = @t AND Status NOT IN ('Accepted', 'Rejected') AND JSON_VALUE(ConnectionJson, '$.profileId') = @profile;
            """, scope.Transaction).With("@t", tenantId).With("@profile", profileId.ToString("D"));
        open = (int)(await reports.ExecuteScalarAsync(ct))!;
        if (open > 0)
        {
            throw new ConflictException("PROFILE_IN_USE", $"Bu bağlantıyla hazırlanan ve sonucu beklenen {open} e-Arşiv raporu var. Raporlar sonuçlanınca tekrar deneyin.");
        }
    }

    private async Task<(ApiProviderProfileView View, string? SecretProtected)> LoadInternalAsync(Guid id, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT Id, TenantId, OwnerUserId, Name, Provider, Channel, Environment, ContractVersion,
                   AccountCode, SecretProtected, TaxId, SenderAlias, ReceiverAlias, SeriesPrefix,
                   EndpointBaseUrl, IsDefault, IsActive, LastVerifiedAt, LastVerificationStatus,
                   CreatedBy, CreatedAt, UpdatedAt
            FROM dbo.ApiProviderProfiles
            WHERE Id = @id AND TenantId = @t;
            """).With("@id", id).With("@t", tenantId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            throw new NotFoundException("API sağlayıcı profili bulunamadı.");
        }

        var owner = reader.IsDBNull(2) ? null : reader.GetString(2);
        if (owner is not null && !string.Equals(owner, userId, StringComparison.OrdinalIgnoreCase))
        {
            throw new ForbiddenOperationException("PROFILE_SCOPE_MISMATCH", "Bu kişisel API profiline yalnızca sahibi erişebilir.");
        }

        var secretProtected = reader.IsDBNull(9) ? null : reader.GetString(9);
        return (ReadView(reader), secretProtected);
    }

    private static ApiProviderProfileView ReadView(SqlDataReader r)
    {
        var provider = r.GetString(4);
        var owner = r.IsDBNull(2) ? null : r.GetString(2);
        return new ApiProviderProfileView(
            Id: r.GetGuid(0),
            TenantId: r.GetGuid(1),
            OwnerUserId: owner,
            IsPersonal: owner is not null,
            Name: r.GetString(3),
            Provider: provider,
            Channel: r.GetString(5),
            Environment: r.GetString(6),
            ContractVersion: r.GetString(7),
            AccountCode: r.IsDBNull(8) ? null : r.GetString(8),
            HasSecret: !r.IsDBNull(9) && !string.IsNullOrEmpty(r.GetString(9)),
            TaxId: r.IsDBNull(10) ? null : r.GetString(10),
            SenderAlias: r.IsDBNull(11) ? null : r.GetString(11),
            ReceiverAlias: r.IsDBNull(12) ? null : r.GetString(12),
            SeriesPrefix: r.IsDBNull(13) ? null : r.GetString(13),
            EndpointBaseUrl: r.IsDBNull(14) ? null : r.GetString(14),
            Capabilities: ResolveCapabilities(provider),
            IsDefault: r.GetBoolean(15),
            IsActive: r.GetBoolean(16),
            LastVerifiedAt: r.IsDBNull(17) ? null : r.GetDateTimeOffset(17),
            LastVerificationStatus: r.IsDBNull(18) ? null : r.GetString(18),
            CreatedBy: r.GetString(19),
            CreatedAt: r.GetDateTimeOffset(20),
            UpdatedAt: r.GetDateTimeOffset(21));
    }

    private static void ValidateRequest(SaveApiProviderProfileRequest req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (string.IsNullOrWhiteSpace(req.Name) || req.Name.Trim().Length > 120)
            throw new ValidationFailedException("SETTINGS_INVALID", "Profil adı 1–120 karakter olmalıdır.", []);
        var cap = Catalog.FirstOrDefault(c => string.Equals(c.Provider, req.Provider, StringComparison.OrdinalIgnoreCase))
            ?? throw (req.Provider?.StartsWith("GibPortal", StringComparison.OrdinalIgnoreCase) == true
                ? new ValidationFailedException(PortalAutomationPolicy.Code, PortalAutomationPolicy.Explanation, [])
                : new ValidationFailedException("PROVIDER_OPERATION_UNSUPPORTED", $"Desteklenmeyen bağlantı türü: {req.Provider}", []));
        if (!string.Equals(cap.Channel, req.Channel?.Trim(), StringComparison.Ordinal))
            throw new ValidationFailedException("SETTINGS_INVALID", $"{cap.Provider} bağlantısının kanalı '{cap.Channel}' olmalıdır.", []);
        if (string.Equals(cap.Provider, EFaturaDirect, StringComparison.Ordinal)
            && (string.IsNullOrWhiteSpace(req.SenderAlias) || !req.SenderAlias.Trim().StartsWith("urn:mail:", StringComparison.Ordinal)))
            throw new ValidationFailedException("SETTINGS_INVALID", "e-Fatura gönderimi için 'urn:mail:' ile başlayan gönderici birim etiketi (GB) zorunludur.", []);
        if (req.Environment is not ("Test" or "Production"))
            throw new ValidationFailedException("PROFILE_ENVIRONMENT_MISMATCH", "Ortam yalnızca 'Test' veya 'Production' olabilir.", []);
        if (!cap.SupportedEnvironments.Contains(req.Environment, StringComparer.OrdinalIgnoreCase))
            throw new ValidationFailedException("PROFILE_ENVIRONMENT_MISMATCH", $"{cap.Provider} sağlayıcısı {req.Environment} ortamını desteklemiyor.", []);
        if (!string.IsNullOrWhiteSpace(req.SeriesPrefix))
        {
            var p = req.SeriesPrefix.Trim().ToUpperInvariant();
            if (p.Length != 3 || !p.All(char.IsLetterOrDigit) || p is "GIB" or "TSL")
                throw new ValidationFailedException("INVOICE_PREFIX_RESERVED", "Seri öneki 3 alfanümerik karakter olmalı ve GIB/TSL olmamalıdır.", []);
        }
    }

    private static string? NormalizeEndpoint(string provider, string environment, string? rawUrl)
    {
        var env = string.Equals(environment, "Production", StringComparison.OrdinalIgnoreCase)
            ? GibPortalEnvironment.Production
            : GibPortalEnvironment.Test;

        if (string.Equals(provider, EFaturaDirect, StringComparison.OrdinalIgnoreCase))
        {
            return GibDirectSoapClient.ResolveEFaturaEndpoint(env, rawUrl);
        }

        if (string.Equals(provider, EArsivDirect, StringComparison.OrdinalIgnoreCase))
        {
            // Canlı e-Arşiv adresi GİB başvuru onayında bildirilir; girilene kadar boş kalır.
            return env == GibPortalEnvironment.Production && string.IsNullOrWhiteSpace(rawUrl)
                ? null
                : GibDirectSoapClient.ResolveEArsivEndpoint(env, rawUrl);
        }

        if (string.Equals(provider, "Sandbox", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        throw new ValidationFailedException("PROVIDER_OPERATION_UNSUPPORTED", $"Desteklenmeyen bağlantı türü: {provider}", []);
    }

    private static string? ExtractHost(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.IdnHost : null;

    private static async Task ClearDefaultsAsync(DbScope scope, Guid tenantId, string? owner, string provider, string env, CancellationToken ct)
    {
        await using var cmd = scope.Connection.Command("""
            UPDATE dbo.ApiProviderProfiles
            SET IsDefault = 0
            WHERE TenantId = @t AND Provider = @provider AND Environment = @env
              AND ((@owner IS NULL AND OwnerUserId IS NULL) OR OwnerUserId = @owner);
            """, scope.Transaction).With("@t", tenantId).With("@provider", provider).With("@env", env).With("@owner", owner);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
