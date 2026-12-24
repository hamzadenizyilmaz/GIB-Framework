using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.GibPortal;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Compliance;

namespace GIBFramework.Services.GibPortal;

public sealed record EFaturaPortalStatus(
    bool Connected,
    GibPortalEnvironment? Environment,
    string? PortalTaxId,
    string? PortalTitle,
    string? PortalUserCode,
    DateTimeOffset? ConnectedAt,
    bool Enabled,
    bool Registered,
    bool ProductionAllowed,
    string Company,
    string Identifier,
    string? TestLoginUrl,
    string? ProductionLoginUrl,
    bool DirectoryReady,
    DateTimeOffset? AsOf,
    string DirectorySource = "Sandbox",
    int DirectoryUserCount = 0);

public sealed class EFaturaPortalService(
    EFaturaPortalClient client,
    EFaturaPortalSessionStore sessions,
    EFaturaOptions options,
    EFaturaDirectory directory,
    ITenantRepository tenants,
    IAuditTrail audit,
    ITenantContext context,
    IClock clock)
{
    public async Task<EFaturaPortalStatus> StatusAsync(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        var company = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");
        if (!company.IsActive) throw new ForbiddenOperationException("TENANT_INACTIVE", "Firma etkin değil.");

        var current = sessions.Get(tenantId, userId)?.Session;
        var testUrl = options.Enabled
            ? EFaturaOptions.ValidateLoginUrl(options.TestLoginUrl, "test.efatura.gov.tr").AbsoluteUri
            : null;
        var prodUrl = options.Enabled && company.Profile.IsEFaturaRegistered && options.AllowProductionLogin
            ? EFaturaOptions.ValidateLoginUrl(options.ProductionLoginUrl, "portal.efatura.gov.tr").AbsoluteUri
            : null;

        return new EFaturaPortalStatus(
            Connected: current is not null,
            Environment: current?.Environment,
            PortalTaxId: current?.PortalTaxId,
            PortalTitle: current?.PortalTitle,
            PortalUserCode: current?.PortalUserCodeMasked,
            ConnectedAt: current?.ConnectedAt,
            Enabled: options.Enabled,
            Registered: company.Profile.IsEFaturaRegistered,
            ProductionAllowed: options.AllowProductionLogin,
            Company: company.Profile.Title,
            Identifier: MaskTaxId(company.Profile.TaxId),
            TestLoginUrl: testUrl,
            ProductionLoginUrl: prodUrl,
            DirectoryReady: directory.Ready && !directory.Sandbox,
            AsOf: directory.AsOf,
            DirectorySource: directory.ActiveSource,
            DirectoryUserCount: directory.ActiveUserCount);
    }

    public async Task<EFaturaTestUser> SuggestTestUserAsync(CancellationToken ct)
    {
        if (!options.Enabled)
        {
            throw new ProviderUnavailableException("GİB e-Fatura Portal bağlantısı devre dışı (EFatura:Enabled=false).");
        }

        try
        {
            return await client.SuggestTestUserAsync(ct);
        }
        catch (GibPortalException ex)
        {
            throw new ProviderUnavailableException(ex.Message);
        }
    }

    public async Task<EFaturaPortalStatus> ConnectAsync(GibPortalEnvironment environment, string userCode, string password, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            throw new ProviderUnavailableException("GİB e-Fatura Portal bağlantısı devre dışı (EFatura:Enabled=false).");
        }

        if (environment == GibPortalEnvironment.Production)
        {
            throw new ForbiddenOperationException(
                "EFATURA_PROD_REQUIRES_CERT",
                "Canlı GİB e-Fatura Portalı mali mühür veya e-imza gerektirir; kullanıcı kodu ve şifre yalnızca Test portalında kullanılabilir.");
        }

        if (string.IsNullOrWhiteSpace(userCode) || string.IsNullOrEmpty(password))
        {
            throw new ValidationFailedException("EFATURA_PORTAL_CREDENTIALS", "GİB e-Fatura kullanıcı kodu ve şifre zorunludur.", []);
        }

        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");
        if (!tenant.IsActive) throw new ForbiddenOperationException("TENANT_INACTIVE", "Firma etkin değil.");

        EFaturaLoginResult login;
        try
        {
            login = await client.LoginTestAsync(userCode.Trim(), password, ct);
        }
        catch (GibPortalException ex)
        {
            await AuditAsync("EFATURA_PORTAL_LOGIN_FAILED", tenantId.ToString(), "Failure", new { environment, user = MaskCode(userCode) }, ex.Message, ct);
            throw new ForbiddenOperationException("EFATURA_PORTAL_LOGIN_FAILED", ex.Message);
        }

        sessions.Save(new EFaturaPortalSession(tenantId, userId, environment, MaskCode(login.UserCode), login.TaxId, login.Title, clock.UtcNow), login.Token);
        await AuditAsync("EFATURA_PORTAL_CONNECTED", tenantId.ToString(), "Success", new { environment, user = MaskCode(login.UserCode), portalTaxId = login.TaxId }, null, ct);

        // Immediately sync GİB's live INVOICE PK directory when connecting so taxpayer lookups use real GİB data.
        if (!directory.HasVerifiedSnapshot)
        {
            try
            {
                var entries = await client.FetchRegisteredInvoiceUsersAsync(login.Token, ct);
                if (entries.Count > 0)
                {
                    directory.LoadLivePortalSnapshot(entries, clock.UtcNow);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Best-effort auto-sync on connect; user can also trigger SyncDirectoryAsync explicitly.
            }
        }

        return await StatusAsync(ct);
    }

    public async Task<EFaturaPortalStatus> SyncDirectoryAsync(CancellationToken ct)
    {
        var (_, token) = RequireSession();
        var entries = await client.FetchRegisteredInvoiceUsersAsync(token, ct);
        directory.LoadLivePortalSnapshot(entries, clock.UtcNow);
        await AuditAsync("EFATURA_PK_DIRECTORY_SYNCED", context.RequireTenant().ToString(), "Success", new { users = directory.ActiveUserCount }, null, ct);
        return await StatusAsync(ct);
    }

    public async Task DisconnectAsync(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        if (sessions.Get(tenantId, userId) is { } current)
        {
            sessions.Remove(tenantId, userId);
            await client.LogoutTestAsync(current.Token, ct);
            await AuditAsync("EFATURA_PORTAL_DISCONNECTED", tenantId.ToString(), "Success", new { current.Session.Environment }, null, ct);
        }
    }

    public async Task<IReadOnlyList<EFaturaPortalDocumentRow>> ListDocumentsAsync(DateOnly from, DateOnly to, bool incoming, CancellationToken ct)
    {
        ValidateRange(from, to);
        var (_, token) = RequireSession();
        return incoming
            ? await client.ListIncomingAsync(token, from, to, ct)
            : await client.ListOutgoingAsync(token, from, to, ct);
    }

    public async Task<string> GetDocumentHtmlAsync(string uuid, bool incoming, string? docType, CancellationToken ct)
    {
        if (!Guid.TryParse(uuid, out var parsed) || parsed == Guid.Empty)
        {
            throw new ValidationFailedException("EFATURA_UUID", "Geçerli bir fatura ETTN/UUID değeri gereklidir.", []);
        }

        var (_, token) = RequireSession();
        return await client.GetDocumentHtmlAsync(token, parsed.ToString("D"), incoming, docType, ct);
    }

    private (EFaturaPortalSession Session, string Token) RequireSession() =>
        sessions.Get(context.RequireTenant(), context.RequireUser())
        ?? throw new ForbiddenOperationException("EFATURA_PORTAL_NOT_CONNECTED", "Bu işlem için önce GİB e-Fatura Portal'a bağlanın.");

    private static void ValidateRange(DateOnly from, DateOnly to)
    {
        if (to < from)
            throw new ValidationFailedException("DATE_RANGE", "Bitiş tarihi başlangıç tarihinden önce olamaz.", []);
        if (to.DayNumber - from.DayNumber > 366)
            throw new ValidationFailedException("DATE_RANGE", "GİB e-Fatura sorgusu en fazla 366 günlük (1 yıl) aralık için yapılabilir.", []);
    }

    internal static string MaskTaxId(string? raw)
    {
        var value = raw?.Trim() ?? string.Empty;
        if (TaxIdentifier.TryParse(value, out var parsed, out _))
            return parsed.Masked();
        return value.Length >= 5
            ? string.Concat(value.AsSpan(0, 3), new string('*', value.Length - 5), value.AsSpan(value.Length - 2))
            : "***";
    }

    private static string MaskCode(string code)
    {
        var trimmed = code.Trim();
        return trimmed.Length <= 4 ? "****" : string.Concat(trimmed.AsSpan(0, 2), new string('*', trimmed.Length - 4), trimmed.AsSpan(trimmed.Length - 2));
    }

    private Task AuditAsync(string action, string entityId, string result, object? data, string? failure, CancellationToken ct) =>
        audit.AppendActorAsync(context.RequireTenant(), new AuditEntry(action, "EFaturaPortal", entityId, result, data, failure), ct);
}
