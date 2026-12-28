using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GIBFramework.Services.Signing;

namespace GIBFramework.Infrastructure.Signing;

public sealed class SigningProviderFactory(IEnumerable<ISigningProvider> providers)
{
    public ISigningProvider Get(SigningMode mode) => providers.FirstOrDefault(p => p.Mode == mode)
        ?? throw new DomainException("SIGN_CERT_NOT_CONFIGURED", "Seçilen imza yöntemi bu sunucuda kullanılamıyor.");

    public SigningCredential Open(SigningKeyReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return Get(reference.Mode).Open(reference);
    }
}

public sealed class DynamicSigningCertificateProvider(
    SigningOptions options,
    IClock clock,
    SigningProviderFactory? providers = null,
    IHttpContextAccessor? httpContextAccessor = null,
    WebSigningSessionStore? webSessions = null) : ISigningCertificateProvider, IDisposable
{
    private readonly Lock _gate = new();
    private readonly SigningProviderFactory _providers = providers ?? new SigningProviderFactory([new WindowsSigningProvider(), new Pkcs11SigningProvider(options)]);
    private X509Certificate2? _development;

    public SigningMode Mode => WebSession() is { } web && webSessions!.TryResolveMode(web.TenantId, web.UserId, out var mode) ? mode
        : SigningScope.Current?.Mode ?? options.Mode;

    public X509Certificate2 GetSigningCertificate()
    {
        using var credential = GetSigningCredential();
        return X509CertificateLoader.LoadCertificate(credential.Certificate.RawData);
    }

    public SigningCredential GetSigningCredential()
    {
        if (WebSession() is { } web && webSessions!.TryOpen(web.TenantId, web.UserId, out var session)) return session;
        if (SigningScope.Current is { } policy) return _providers.Open(policy);
        if (options.Mode != SigningMode.DevSelfSigned)
            return _providers.Open(new SigningKeyReference(options.Mode, options.Thumbprint, options.StoreLocation, options.ModuleName));
        lock (_gate)
        {
            _development ??= DevelopmentCertificate.Create(clock.UtcNow);
            return SigningCredential.FromCertificate(_development);
        }
    }

    private (Guid TenantId, string UserId)? WebSession()
    {
        if (webSessions is null || httpContextAccessor?.HttpContext is not { } http) return null;
        var context = http.RequestServices.GetService<ITenantContext>();
        return context?.TenantId is { } tenantId && !string.IsNullOrWhiteSpace(context.UserId) ? (tenantId, context.UserId) : null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _development?.Dispose();
            _development = null;
        }
    }
}

public static class DevelopmentCertificate
{
    public static X509Certificate2 Create(DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var request = new CertificateRequest("CN=GIB Framework Test, O=GIB Framework, C=TR", key, HashAlgorithmName.SHA384);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, critical: true));
        return request.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(1));
    }
}

public sealed class WindowsSigningProvider : ISigningProvider
{
    public SigningMode Mode => SigningMode.WindowsStore;

    public SigningCredential Open(SigningKeyReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (string.IsNullOrWhiteSpace(reference.Thumbprint))
        {
            throw new DomainException(
                "SIGN_CERT_NOT_CONFIGURED",
                "İmza sertifikası yapılandırılmamış. E-İmza Merkezi'nden bir sertifika seçin veya platform sistem ayarlarında geçerli bir parmak izi girin (test/demo ortamında DevSelfSigned seçilebilir).");
        }

        var location = Location(reference.StoreLocation);
        using var store = new X509Store(StoreName.My, location);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var thumbprint = reference.Thumbprint.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        var matches = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false);
        foreach (var extra in matches.Skip(1)) extra.Dispose();
        var selected = matches.FirstOrDefault() ?? throw new DomainException(
            "SIGN_CERT_NOT_FOUND",
            $"İmza sertifikası Windows sertifika deposunda bulunamadı ({location}\\My\\{thumbprint}).");
        if (!selected.HasPrivateKey)
        {
            selected.Dispose();
            throw new DomainException(
                "SIGN_NO_PRIVATE_KEY",
                "Sertifikanın özel anahtarına erişim yok (Mali Mühür/HSM token takılı mı, KSP/CNG sürücüsü kurulu mu, servis hesabına erişim yetkisi verildi mi?).");
        }

        try
        {
            return SigningCredential.FromCertificate(selected, ownsCertificate: true);
        }
        catch
        {
            selected.Dispose();
            throw;
        }
    }

    public IReadOnlyList<X509Certificate2> List(SigningKeyReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        try
        {
            using var store = new X509Store(StoreName.My, Location(reference.StoreLocation));
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            return [.. store.Certificates];
        }
        catch (CryptographicException)
        {
            return [];
        }
    }

    private static StoreLocation Location(string? value) =>
        string.IsNullOrWhiteSpace(value) ? StoreLocation.LocalMachine
        : Enum.TryParse<StoreLocation>(value.Trim(), ignoreCase: true, out var location) && Enum.IsDefined(location) ? location
        : throw new DomainException("SIGN_STORE_INVALID", $"Geçersiz sertifika deposu konumu: '{value}'. LocalMachine veya CurrentUser kullanın.");
}
