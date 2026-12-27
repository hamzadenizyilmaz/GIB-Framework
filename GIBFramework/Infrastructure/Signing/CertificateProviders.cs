using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GIBFramework.Services.Signing;

namespace GIBFramework.Infrastructure.Signing;

public sealed class DynamicSigningCertificateProvider(
    SigningOptions options,
    IClock clock,
    IHttpContextAccessor? httpContextAccessor = null,
    WebSigningSessionStore? webSessions = null) : ISigningCertificateProvider, IDisposable
{
    private readonly Lock _gate = new();
    private SigningMode? _cachedMode;
    private string? _cachedKey;
    private X509Certificate2? _cachedCert;

    public SigningMode Mode
    {
        get
        {
            if (TryResolveWebMode(out var webMode))
            {
                return webMode;
            }

            return options.Mode;
        }
    }

    public X509Certificate2 GetSigningCertificate()
    {
        if (TryResolveWebSession(out _, out var webCert, out var isBridge))
        {
            if (isBridge)
            {
                throw new DomainException(
                    "SIGN_USE_LOCAL_BRIDGE",
                    "Aktif E-İmza / Mali Mühür bağlantınız Yerel PC USB Köprüsü üzerindedir. İmzalama tarayıcı köprüsü üzerinden gerçekleştirilir.");
            }

            if (webCert is not null)
            {
                return webCert;
            }
        }

        lock (_gate)
        {
            var mode = options.Mode;
            if (mode == SigningMode.Pkcs11)
            {
                throw new DomainException(
                    "SIGN_PKCS11_UNSUPPORTED",
                    "PKCS#11 doğrudan sağlayıcısı bu sürümde desteklenmiyor. HSM üreticisinin Windows KSP/CNG sağlayıcısı ile Signing:Mode=WindowsStore kullanın.");
            }

            if (mode == SigningMode.DevSelfSigned)
            {
                if (_cachedCert is not null && _cachedMode == SigningMode.DevSelfSigned)
                {
                    return _cachedCert;
                }

                ReplaceCache(SigningMode.DevSelfSigned, "dev", DevSelfSignedCertificateProvider.Create(clock.UtcNow));
                return _cachedCert!;
            }

            var normalizedThumbprint = (options.Thumbprint ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
            var location = string.IsNullOrWhiteSpace(options.StoreLocation) ? nameof(StoreLocation.LocalMachine) : options.StoreLocation.Trim();
            var key = $"{location}|{normalizedThumbprint}";
            if (_cachedCert is not null && _cachedMode == SigningMode.WindowsStore && string.Equals(_cachedKey, key, StringComparison.Ordinal))
            {
                return _cachedCert;
            }

            var resolved = WindowsStoreCertificateProvider.Find(options);
            ReplaceCache(SigningMode.WindowsStore, key, resolved);
            return _cachedCert!;
        }
    }

    private bool TryResolveWebMode(out SigningMode mode)
    {
        mode = options.Mode;
        if (webSessions is null || httpContextAccessor?.HttpContext is not { } http)
        {
            return false;
        }

        var tenantContext = http.RequestServices.GetService<ITenantContext>();
        if (tenantContext?.TenantId is not { } tenantId || string.IsNullOrWhiteSpace(tenantContext.UserId))
        {
            return false;
        }

        return webSessions.TryResolveMode(tenantId, tenantContext.UserId, out mode);
    }

    private bool TryResolveWebSession(out SigningMode mode, out X509Certificate2? cert, out bool isBridge)
    {
        mode = options.Mode;
        cert = null;
        isBridge = false;
        if (webSessions is null || httpContextAccessor?.HttpContext is not { } http)
        {
            return false;
        }

        var tenantContext = http.RequestServices.GetService<ITenantContext>();
        if (tenantContext?.TenantId is not { } tenantId || string.IsNullOrWhiteSpace(tenantContext.UserId))
        {
            return false;
        }

        return webSessions.TryResolveActiveCertificate(tenantId, tenantContext.UserId, out mode, out cert, out isBridge);
    }

    private void ReplaceCache(SigningMode mode, string key, X509Certificate2 cert)
    {
        _cachedCert?.Dispose();
        _cachedCert = cert;
        _cachedMode = mode;
        _cachedKey = key;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _cachedCert?.Dispose();
            _cachedCert = null;
            _cachedMode = null;
            _cachedKey = null;
        }
    }
}

public sealed class DevSelfSignedCertificateProvider(IClock clock) : ISigningCertificateProvider, IDisposable
{
    private readonly Lazy<X509Certificate2> _certificate = new(() => Create(clock.UtcNow));

    public SigningMode Mode => SigningMode.DevSelfSigned;

    public X509Certificate2 GetSigningCertificate() => _certificate.Value;

    public void Dispose()
    {
        if (_certificate.IsValueCreated)
        {
            _certificate.Value.Dispose();
        }
    }

    internal static X509Certificate2 Create(DateTimeOffset now)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=GIB Framework Test, O=GIB Framework, C=TR",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, critical: true));
        return request.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(1));
    }
}

public sealed class WindowsStoreCertificateProvider(SigningOptions options) : ISigningCertificateProvider, IDisposable
{
    private readonly Lock _gate = new();
    private X509Certificate2? _certificate;

    public SigningMode Mode => SigningMode.WindowsStore;

    public X509Certificate2 GetSigningCertificate()
    {
        lock (_gate)
        {
            _certificate ??= Find(options);
            return _certificate;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _certificate?.Dispose();
            _certificate = null;
        }
    }

    internal static X509Certificate2 Find(SigningOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Thumbprint))
        {
            throw new DomainException(
                "SIGN_CERT_NOT_CONFIGURED",
                "İmza sertifikası (Signing:Thumbprint) yapılandırılmamış. Platform Sistem Ayarları üzerinden geçerli bir Windows sertifika parmak izi girin (test/demo ortamında DevSelfSigned seçilebilir).");
        }

        if (!Enum.TryParse<StoreLocation>(options.StoreLocation, ignoreCase: true, out var location))
        {
            throw new DomainException(
                "SIGN_STORE_INVALID",
                $"Geçersiz sertifika deposu konumu: '{options.StoreLocation}'. LocalMachine veya CurrentUser kullanın.");
        }

        using var store = new X509Store(StoreName.My, location);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var thumbprint = options.Thumbprint.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        var matches = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false);
        X509Certificate2? selected = null;
        try
        {
            foreach (var candidate in matches)
            {
                if (selected is null)
                {
                    selected = candidate;
                }
                else
                {
                    candidate.Dispose();
                }
            }

            if (selected is null)
            {
                throw new DomainException(
                    "SIGN_CERT_NOT_FOUND",
                    $"İmza sertifikası Windows sertifika deposunda bulunamadı ({location}\\My\\{thumbprint}).");
            }

            if (!selected.HasPrivateKey)
            {
                selected.Dispose();
                throw new DomainException(
                    "SIGN_NO_PRIVATE_KEY",
                    "Sertifikanın özel anahtarına erişim yok (Mali Mühür/HSM token takılı mı, KSP/CNG sürücüsü kurulu mu, servis hesabına erişim yetkisi verildi mi?).");
            }

            return selected;
        }
        catch
        {
            selected?.Dispose();
            throw;
        }
    }
}

public sealed class Pkcs11CertificateProvider : ISigningCertificateProvider
{
    public SigningMode Mode => SigningMode.Pkcs11;

    public X509Certificate2 GetSigningCertificate() =>
        throw new DomainException(
            "SIGN_PKCS11_UNSUPPORTED",
            "PKCS#11 doğrudan sağlayıcısı bu sürümde desteklenmiyor. HSM üreticisinin Windows KSP/CNG sağlayıcısı ile Signing:Mode=WindowsStore kullanın.");
}
