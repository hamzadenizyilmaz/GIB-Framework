using System.Security.Cryptography;
using GIBFramework.Base.Extensions;
using GIBFramework.DAL.Signing;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.Signing;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Signing;

namespace GIBFramework.Services.Signing;

public sealed record SigningKeyInspection(bool Ready, string? Code, string? Message, CertificateReport? Certificate);

public sealed record ServerCertificateView(SigningKeyReference Key, DiscoveredCertificateDto Certificate);

public sealed record SigningModuleView(string Name, bool Available, string? Problem);

public sealed class SigningPolicyService(
    SigningRepository repository,
    SigningProviderFactory providers,
    CertificateValidationService validation,
    WebSigningSessionStore sessions,
    ITenantRepository tenants,
    SigningOptions options,
    ITenantContext context,
    IAuditTrail audit,
    IClock clock)
{
    public Task<SigningPolicy> GetAsync(Guid tenantId, CancellationToken ct) => repository.PolicyAsync(tenantId, ct);

    public async Task<SigningKeyReference?> ServerKeyAsync(Guid tenantId, CancellationToken ct) =>
        await repository.PolicyAsync(tenantId, ct) is { Method: SigningMethod.Server, Key: { } key } ? key : null;

    public async Task<SigningKeyReference?> InteractiveKeyAsync(Guid tenantId, CancellationToken ct) =>
        !context.IsSystem && context.UserId is { } user && sessions.TryResolveMode(tenantId, user, out _) ? null : await ServerKeyAsync(tenantId, ct);

    public async Task<SigningPolicy> SaveAsync(Guid tenantId, SigningMethod method, bool autoApprove, decimal? autoApproveLimit, CancellationToken ct)
    {
        if (!Enum.IsDefined(method)) throw new ValidationFailedException("SIGN_POLICY_INVALID", "Geçersiz imzalama yöntemi.", []);
        if (autoApproveLimit is <= 0 or > 99_999_999_999_999m) throw new ValidationFailedException("SIGN_POLICY_INVALID", "Otomatik onay üst sınırı sıfırdan büyük olmalıdır.", []);
        var current = await repository.PolicyAsync(tenantId, ct);
        if (method == SigningMethod.Server && current.Key is null)
            throw new ValidationFailedException("SIGN_SERVER_KEY_REQUIRED", "Sunucu imzası için platform yöneticisinin bu firmaya bir HSM veya sunucu sertifikası ataması gerekir.", []);
        var saved = current with { Method = method, AutoApprove = autoApprove, AutoApproveLimit = autoApproveLimit, UpdatedBy = context.RequireUser(), UpdatedAt = clock.UtcNow };
        await repository.SavePolicyAsync(saved, ct);
        await audit.AppendActorAsync(tenantId, new AuditEntry("SIGNING_POLICY_UPDATED", "SigningPolicy", tenantId.ToString(), Data: new
        {
            method = method.ToString(), autoApprove, autoApproveLimit, previous = new { method = current.Method.ToString(), current.AutoApprove, current.AutoApproveLimit },
        }), ct);
        return saved;
    }

    public async Task<SigningPolicy> AssignKeyAsync(Guid tenantId, SigningKeyReference? key, CancellationToken ct)
    {
        var current = await repository.PolicyAsync(tenantId, ct);
        if (key is not null)
        {
            key = Normalize(key);
            var inspection = await InspectAsync(tenantId, key, ct);
            if (!inspection.Ready) throw new ValidationFailedException(inspection.Code!, inspection.Message!, inspection.Certificate?.Problems ?? []);
        }

        var now = clock.UtcNow;
        var actor = context.RequireUser();
        var saved = current with
        {
            Method = key is null ? SigningMethod.Device : current.Method,
            Key = key,
            KeyApprovedBy = key is null ? null : actor,
            KeyApprovedAt = key is null ? null : now,
            KeyNoticeDays = null,
            UpdatedBy = actor,
            UpdatedAt = now,
        };
        await repository.SavePolicyAsync(saved, ct);
        await audit.AppendActorAsync(tenantId, new AuditEntry(key is null ? "SIGNING_KEY_REMOVED" : "SIGNING_KEY_ASSIGNED", "SigningPolicy", tenantId.ToString(),
            Data: new { source = (key ?? current.Key)?.Mode.ToString(), (key ?? current.Key)?.Thumbprint, (key ?? current.Key)?.Module }), ct);
        return saved;
    }

    public async Task<SigningKeyInspection> InspectAsync(Guid tenantId, SigningKeyReference key, CancellationToken ct)
    {
        var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");
        try
        {
            using var credential = providers.Open(Normalize(key));
            SigningAlgorithms.Probe(credential);
            var report = await validation.ValidateAsync(credential.Certificate, tenant.Profile.TaxId, ct);
            return report.Usable ? new SigningKeyInspection(true, null, null, report) : new SigningKeyInspection(false, "SIGN_CERT_INVALID", string.Join(" ", report.Problems), report);
        }
        catch (Exception ex) when (ex is DomainException or ProviderUnavailableException or CryptographicException)
        {
            var (code, message) = Describe(ex);
            return new SigningKeyInspection(false, code, message, null);
        }
    }

    public (IReadOnlyList<ServerCertificateView> Certificates, IReadOnlyList<SigningModuleView> Modules) ServerCertificates(string? taxId)
    {
        var found = new List<ServerCertificateView>();
        var modules = new List<SigningModuleView>();
        void Add(SigningKeyReference source, string location)
        {
            foreach (var certificate in providers.Get(source.Mode).List(source))
            {
                using (certificate) found.Add(new ServerCertificateView(source with { Thumbprint = certificate.Thumbprint }, sessions.Describe(certificate, location, taxId, source.Mode == SigningMode.Pkcs11 ? true : null)));
            }
        }

        if (OperatingSystem.IsWindows())
        {
            Add(new SigningKeyReference(SigningMode.WindowsStore, string.Empty, "LocalMachine"), "LocalMachine");
            Add(new SigningKeyReference(SigningMode.WindowsStore, string.Empty, "CurrentUser"), "CurrentUser");
        }

        foreach (var module in options.Modules)
        {
            try
            {
                Add(new SigningKeyReference(SigningMode.Pkcs11, string.Empty, Module: module.Name), module.Name);
                modules.Add(new SigningModuleView(module.Name, true, null));
            }
            catch (Exception ex) when (ex is DomainException or ProviderUnavailableException)
            {
                modules.Add(new SigningModuleView(module.Name, false, ex.Message));
            }
        }

        return ([.. found.Where(c => c.Certificate.HasPrivateKey).OrderByDescending(c => c.Certificate.MatchesTenantTaxId).ThenBy(c => c.Certificate.CommonName, StringComparer.CurrentCulture)], modules);
    }

    internal static (string Code, string Message) Describe(Exception ex) => ex switch
    {
        ValidationFailedException v => (v.Code, v.Details.Count > 0 ? $"{v.Message} {string.Join(" ", v.Details.Take(5))}" : v.Message),
        ForbiddenOperationException f => (f.Code, f.Message),
        ConflictException c => (c.Code, c.Message),
        DomainException d => (d.Code, d.Message),
        ProviderUnavailableException => ("SIGN_PROVIDER_UNAVAILABLE", ex.Message),
        CryptographicException => ("SIGN_PROVIDER_UNAVAILABLE", "İmza cihazı işlemi tamamlamadı: " + ex.Message),
        _ => ("SIGN_FAILED", "Beklenmeyen bir hata oluştu; ayrıntı sunucu günlüğündedir."),
    };

    private static SigningKeyReference Normalize(SigningKeyReference key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var thumbprint = (key.Thumbprint ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (key.Mode is not (SigningMode.WindowsStore or SigningMode.Pkcs11) || thumbprint.Length is not (40 or 64) || !thumbprint.All(Uri.IsHexDigit))
            throw new ValidationFailedException("SIGN_POLICY_INVALID", "Sunucu sertifikası listeden seçilmelidir.", []);
        return key.Mode == SigningMode.Pkcs11
            ? new SigningKeyReference(SigningMode.Pkcs11, thumbprint, Module: key.Module)
            : new SigningKeyReference(SigningMode.WindowsStore, thumbprint, string.Equals(key.StoreLocation, "CurrentUser", StringComparison.OrdinalIgnoreCase) ? "CurrentUser" : "LocalMachine");
    }
}
