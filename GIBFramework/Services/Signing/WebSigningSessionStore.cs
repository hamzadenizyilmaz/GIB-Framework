using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GIBFramework.Services.Signing;

public enum WebSigningSource
{
    WindowsStore,
    PfxSession,
    LocalBridge,
    DevSelfSigned,
}

public sealed record DiscoveredCertificateDto(
    string Thumbprint,
    string StoreLocation,
    string Subject,
    string CommonName,
    string Issuer,
    string SerialNumber,
    string? OwnerTaxId,
    string Category,
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo,
    bool HasPrivateKey,
    bool IsValidNow,
    bool MatchesTenantTaxId,
    int DaysLeft);

public sealed record WebSigningSessionView(
    bool Connected,
    string? Source,
    string? Mode,
    string? StoreLocation,
    string? BridgeUrl,
    string? Subject,
    string? CommonName,
    string? Issuer,
    string? SerialNumber,
    string? Thumbprint,
    string? OwnerTaxId,
    string? Category,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    bool? Expired,
    int? DaysLeft,
    bool? MatchesTenantTaxId,
    DateTimeOffset? ConnectedAt,
    DateTimeOffset? LastVerifiedAt);

public sealed record LocalBridgeCertificateRegistration(
    string BridgeUrl,
    string Thumbprint,
    string StoreLocation,
    string Subject,
    string Issuer,
    string SerialNumber,
    string? OwnerTaxId,
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo);

public sealed class WebSigningSessionStore(IClock clock) : IDisposable
{
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);

    private sealed class Entry : IDisposable
    {
        public required Guid TenantId { get; init; }
        public required string UserId { get; init; }
        public required WebSigningSource Source { get; init; }
        public string? StoreLocation { get; init; }
        public string? BridgeUrl { get; init; }
        public required string Subject { get; init; }
        public required string CommonName { get; init; }
        public required string Issuer { get; init; }
        public required string SerialNumber { get; init; }
        public required string Thumbprint { get; init; }
        public string? OwnerTaxId { get; init; }
        public required string Category { get; init; }
        public required DateTimeOffset ValidFrom { get; init; }
        public required DateTimeOffset ValidTo { get; init; }
        public required DateTimeOffset ConnectedAt { get; init; }
        public DateTimeOffset? LastVerifiedAt { get; set; }
        public DateTimeOffset LastUsedAt { get; set; }
        public X509Certificate2? InMemoryCertificate { get; init; }

        public void Dispose() => InMemoryCertificate?.Dispose();
    }

    private readonly ConcurrentDictionary<(Guid TenantId, string UserId), Entry> _sessions = new();

    public WebSigningSessionView GetStatus(Guid tenantId, string userId, string? tenantTaxId)
    {
        var entry = TryGetActive(tenantId, userId);
        if (entry is null)
        {
            return new WebSigningSessionView(
                Connected: false, Source: null, Mode: null, StoreLocation: null, BridgeUrl: null,
                Subject: null, CommonName: null, Issuer: null, SerialNumber: null, Thumbprint: null,
                OwnerTaxId: null, Category: null, ValidFrom: null, ValidTo: null, Expired: null,
                DaysLeft: null, MatchesTenantTaxId: null, ConnectedAt: null, LastVerifiedAt: null);
        }

        var now = clock.UtcNow;
        var daysLeft = Math.Max(0, (int)Math.Floor((entry.ValidTo - now).TotalDays));
        return new WebSigningSessionView(
            Connected: true,
            Source: entry.Source.ToString(),
            Mode: ResolveSigningMode(entry.Source).ToString(),
            StoreLocation: entry.StoreLocation,
            BridgeUrl: entry.BridgeUrl,
            Subject: entry.Subject,
            CommonName: entry.CommonName,
            Issuer: entry.Issuer,
            SerialNumber: entry.SerialNumber,
            Thumbprint: entry.Thumbprint,
            OwnerTaxId: entry.OwnerTaxId,
            Category: entry.Category,
            ValidFrom: entry.ValidFrom,
            ValidTo: entry.ValidTo,
            Expired: entry.ValidTo <= now,
            DaysLeft: daysLeft,
            MatchesTenantTaxId: string.IsNullOrWhiteSpace(tenantTaxId) ? null
                : entry.Source == WebSigningSource.DevSelfSigned
                    ? true
                    : string.Equals(entry.OwnerTaxId, tenantTaxId, StringComparison.Ordinal),
            ConnectedAt: entry.ConnectedAt,
            LastVerifiedAt: entry.LastVerifiedAt);
    }

    public bool TryResolveMode(Guid tenantId, string userId, out SigningMode mode)
    {
        mode = SigningMode.WindowsStore;
        var entry = TryGetActive(tenantId, userId);
        if (entry is null)
        {
            return false;
        }

        mode = ResolveSigningMode(entry.Source);
        return true;
    }

    public bool TryResolveActiveCertificate(Guid tenantId, string userId, out SigningMode mode, out X509Certificate2? certificate, out bool isLocalBridge)
    {
        mode = SigningMode.WindowsStore;
        certificate = null;
        isLocalBridge = false;
        var entry = TryGetActive(tenantId, userId);
        if (entry is null)
        {
            return false;
        }

        entry.LastUsedAt = clock.UtcNow;
        if (entry.Source == WebSigningSource.LocalBridge)
        {
            isLocalBridge = true;
            return true;
        }

        mode = ResolveSigningMode(entry.Source);
        if (entry.Source is WebSigningSource.PfxSession or WebSigningSource.DevSelfSigned)
        {
            if (entry.InMemoryCertificate is null)
            {
                return false;
            }

            certificate = entry.InMemoryCertificate;
            return true;
        }

        // WindowsStore: re-open from store on demand so USB token state is always current.
        certificate = Infrastructure.Signing.WindowsStoreCertificateProvider.Find(new SigningOptions
        {
            Mode = SigningMode.WindowsStore,
            StoreLocation = entry.StoreLocation ?? nameof(StoreLocation.CurrentUser),
            Thumbprint = entry.Thumbprint,
        });
        return true;
    }

    public WebSigningSessionView ConnectWindowsStore(
        Guid tenantId,
        string userId,
        string thumbprint,
        string storeLocation,
        bool verifyPrivateKey,
        string? tenantTaxId)
    {
        var cleanThumbprint = NormalizeThumbprint(thumbprint);
        if (cleanThumbprint.Length < 16)
        {
            throw new ValidationFailedException("ESIGN_THUMBPRINT", "Geçerli bir sertifika parmak izi seçin.", []);
        }

        var normalizedLoc = string.IsNullOrWhiteSpace(storeLocation) ? nameof(StoreLocation.CurrentUser) : storeLocation.Trim();
        using var cert = Infrastructure.Signing.WindowsStoreCertificateProvider.Find(new SigningOptions
        {
            Mode = SigningMode.WindowsStore,
            StoreLocation = normalizedLoc,
            Thumbprint = cleanThumbprint,
        });

        DateTimeOffset? verifiedAt = null;
        if (verifyPrivateKey)
        {
            VerifyRsaSigning(cert);
            verifiedAt = clock.UtcNow;
        }

        var now = clock.UtcNow;
        var entry = BuildEntry(tenantId, userId, WebSigningSource.WindowsStore, normalizedLoc, null, cert, null, now, verifiedAt);
        Replace(tenantId, userId, entry);
        return GetStatus(tenantId, userId, tenantTaxId);
    }

    public WebSigningSessionView ConnectPfx(
        Guid tenantId,
        string userId,
        byte[] pfxBytes,
        string password,
        string? tenantTaxId)
    {
        ArgumentNullException.ThrowIfNull(pfxBytes);
        if (pfxBytes.Length == 0 || pfxBytes.Length > 1024 * 1024)
        {
            throw new ValidationFailedException("ESIGN_PFX_SIZE", "PFX/P12 dosyası boş veya 1 MB sınırını aşıyor.", []);
        }

        X509Certificate2 cert;
        try
        {
            cert = X509CertificateLoader.LoadPkcs12(
                pfxBytes,
                password,
                X509KeyStorageFlags.EphemeralKeySet);
        }
        catch (CryptographicException ex)
        {
            throw new ValidationFailedException("ESIGN_PFX_INVALID", "PFX/P12 sertifikası açılamadı (parola/PIN hatalı veya dosya bozuk olabilir): " + ex.Message, []);
        }

        try
        {
            if (!cert.HasPrivateKey)
            {
                throw new DomainException("SIGN_NO_PRIVATE_KEY", "Yüklenen PFX/P12 dosyasında özel anahtar bulunmuyor.");
            }

            VerifyRsaSigning(cert);
            var now = clock.UtcNow;
            var entry = BuildEntry(tenantId, userId, WebSigningSource.PfxSession, "Memory", null, cert, cert, now, now);
            Replace(tenantId, userId, entry);
            return GetStatus(tenantId, userId, tenantTaxId);
        }
        catch
        {
            cert.Dispose();
            throw;
        }
    }

    public WebSigningSessionView ConnectLocalBridge(
        Guid tenantId,
        string userId,
        LocalBridgeCertificateRegistration reg,
        string? tenantTaxId)
    {
        ArgumentNullException.ThrowIfNull(reg);
        if (string.IsNullOrWhiteSpace(reg.Thumbprint) || string.IsNullOrWhiteSpace(reg.Subject))
        {
            throw new ValidationFailedException("ESIGN_BRIDGE_CERT", "Yerel köprü sertifika bilgileri eksik.", []);
        }

        if (!Uri.TryCreate(reg.BridgeUrl, UriKind.Absolute, out var uri)
            || uri.Host is not ("127.0.0.1" or "localhost"))
        {
            throw new ValidationFailedException("ESIGN_BRIDGE_URL", "Yerel imza köprüsü yalnızca 127.0.0.1 veya localhost adresinde olabilir.", []);
        }

        var now = clock.UtcNow;
        var entry = new Entry
        {
            TenantId = tenantId,
            UserId = userId,
            Source = WebSigningSource.LocalBridge,
            StoreLocation = string.IsNullOrWhiteSpace(reg.StoreLocation) ? "CurrentUser" : reg.StoreLocation.Trim(),
            BridgeUrl = uri.AbsoluteUri.TrimEnd('/'),
            Subject = reg.Subject.Trim(),
            CommonName = ExtractCommonName(reg.Subject),
            Issuer = reg.Issuer?.Trim() ?? string.Empty,
            SerialNumber = reg.SerialNumber?.Trim() ?? string.Empty,
            Thumbprint = NormalizeThumbprint(reg.Thumbprint),
            OwnerTaxId = string.IsNullOrWhiteSpace(reg.OwnerTaxId) ? null : reg.OwnerTaxId.Trim(),
            Category = ClassifyCertificate(reg.Subject, reg.Issuer ?? string.Empty),
            ValidFrom = reg.ValidFrom,
            ValidTo = reg.ValidTo,
            ConnectedAt = now,
            LastVerifiedAt = now,
            LastUsedAt = now,
        };

        Replace(tenantId, userId, entry);
        return GetStatus(tenantId, userId, tenantTaxId);
    }

    public WebSigningSessionView ConnectDevSelfSigned(Guid tenantId, string userId, string? tenantTaxId)
    {
        var now = clock.UtcNow;
        var cert = Infrastructure.Signing.DevSelfSignedCertificateProvider.Create(now);
        var entry = BuildEntry(tenantId, userId, WebSigningSource.DevSelfSigned, "DevMemory", null, cert, cert, now, now);
        Replace(tenantId, userId, entry);
        return GetStatus(tenantId, userId, tenantTaxId);
    }

    public DateTimeOffset TestSignActiveSession(Guid tenantId, string userId)
    {
        var entry = TryGetActive(tenantId, userId)
            ?? throw new DomainException("ESIGN_NOT_CONNECTED", "Aktif bir E-İmza / Mali Mühür oturumu bulunamadı. Önce sertifikanızı bağlayın.");

        if (entry.Source == WebSigningSource.LocalBridge)
        {
            throw new DomainException("SIGN_USE_LOCAL_BRIDGE", "Yerel USB köprüsü testi doğrudan tarayıcı üzerinden yerel köprüye gönderilir.");
        }

        if (entry.Source is WebSigningSource.PfxSession or WebSigningSource.DevSelfSigned)
        {
            if (entry.InMemoryCertificate is null)
            {
                throw new DomainException("ESIGN_NOT_CONNECTED", "Sertifika oturumu geçersiz; yeniden bağlanın.");
            }

            VerifyRsaSigning(entry.InMemoryCertificate);
        }
        else
        {
            using var cert = Infrastructure.Signing.WindowsStoreCertificateProvider.Find(new SigningOptions
            {
                Mode = SigningMode.WindowsStore,
                StoreLocation = entry.StoreLocation ?? nameof(StoreLocation.CurrentUser),
                Thumbprint = entry.Thumbprint,
            });
            VerifyRsaSigning(cert);
        }

        var now = clock.UtcNow;
        entry.LastVerifiedAt = now;
        entry.LastUsedAt = now;
        return now;
    }

    public bool Disconnect(Guid tenantId, string userId)
    {
        if (_sessions.TryRemove((tenantId, userId), out var removed))
        {
            removed.Dispose();
            return true;
        }

        return false;
    }

    public void DisconnectUser(string userId)
    {
        foreach (var key in _sessions.Keys.Where(k => string.Equals(k.UserId, userId, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            if (_sessions.TryRemove(key, out var removed))
            {
                removed.Dispose();
            }
        }
    }

    public IReadOnlyList<DiscoveredCertificateDto> DiscoverWindowsCertificates(string? tenantTaxId)
    {
        var list = new List<DiscoveredCertificateDto>();
        if (!OperatingSystem.IsWindows())
        {
            return list;
        }

        var now = clock.UtcNow;
        foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            try
            {
                using var store = new X509Store(StoreName.My, location);
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                foreach (var cert in store.Certificates)
                {
                    using (cert)
                    {
                        var ownerTaxId = XadesSigner.OwnerTaxId(cert);
                        var validFrom = new DateTimeOffset(cert.NotBefore.ToUniversalTime(), TimeSpan.Zero);
                        var validTo = new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero);
                        var isValidNow = now >= validFrom && now <= validTo;
                        var daysLeft = Math.Max(0, (int)Math.Floor((validTo - now).TotalDays));
                        var category = ClassifyCertificate(cert.Subject, cert.Issuer);
                        var matchesTenant = !string.IsNullOrWhiteSpace(tenantTaxId)
                            && string.Equals(ownerTaxId, tenantTaxId, StringComparison.Ordinal);

                        list.Add(new DiscoveredCertificateDto(
                            Thumbprint: NormalizeThumbprint(cert.Thumbprint),
                            StoreLocation: location.ToString(),
                            Subject: cert.Subject,
                            CommonName: ExtractCommonName(cert.Subject),
                            Issuer: cert.Issuer,
                            SerialNumber: cert.SerialNumber ?? string.Empty,
                            OwnerTaxId: ownerTaxId,
                            Category: category,
                            ValidFrom: validFrom,
                            ValidTo: validTo,
                            HasPrivateKey: cert.HasPrivateKey,
                            IsValidNow: isValidNow,
                            MatchesTenantTaxId: matchesTenant,
                            DaysLeft: daysLeft));
                    }
                }
            }
            catch (CryptographicException)
            {
                // Store may not exist or lack read access for this account; skip cleanly.
            }
        }

        return list
            .OrderByDescending(c => c.MatchesTenantTaxId)
            .ThenByDescending(c => c.HasPrivateKey && c.IsValidNow)
            .ThenByDescending(c => c.Category is "Mali Mühür" or "E-İmza (NES)")
            .ThenByDescending(c => c.ValidTo)
            .ToArray();
    }

    internal static void VerifyRsaSigning(X509Certificate2 cert)
    {
        using var rsa = cert.GetRSAPrivateKey()
            ?? throw new DomainException("SIGN_NO_PRIVATE_KEY", "Sertifikanın RSA özel anahtarına erişilemedi (USB token takılı mı, PIN doğru mu?).");

        var challenge = RandomNumberGenerator.GetBytes(32);
        byte[] signature;
        try
        {
            signature = rsa.SignData(challenge, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (CryptographicException ex)
        {
            throw new DomainException("SIGN_TOKEN_ERROR", "Akıllı kart / E-İmza imzalama doğrulaması başarısız (PIN iptal edilmiş veya kart çıkarılmış olabilir): " + ex.Message);
        }

        using var pub = cert.GetRSAPublicKey()
            ?? throw new DomainException("SIGN_NO_PUBLIC_KEY", "Sertifikanın genel anahtarı okunamadı.");
        if (!pub.VerifyData(challenge, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
        {
            throw new DomainException("SIGN_VERIFY_FAILED", "Üretilen test imzası sertifika genel anahtarıyla doğrulanamadı.");
        }
    }

    internal static string ExtractCommonName(string subject)
    {
        if (string.IsNullOrWhiteSpace(subject)) return string.Empty;
        foreach (var part in subject.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed[3..].Trim();
            }
        }
        return subject;
    }

    internal static string ClassifyCertificate(string subject, string issuer)
    {
        var combined = $"{subject} {issuer}";
        if (combined.Contains("Mali Mühür", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Mali Muhur", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("MALİ MÜHÜR", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("MALI MUHUR", StringComparison.OrdinalIgnoreCase))
        {
            return "Mali Mühür";
        }

        if (combined.Contains("Kamu SM", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("KamuSM", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("TÜBİTAK", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("TUBITAK", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("E-Tuğra", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("E-Tugra", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("TURKTRUST", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("E-GÜVEN", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("E-GUVEN", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("TÜRKKEP", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("TURKKEP", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Nitelikli Elektronik", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("NES", StringComparison.OrdinalIgnoreCase))
        {
            return "E-İmza (NES)";
        }

        if (combined.Contains("GIB Framework Test", StringComparison.OrdinalIgnoreCase))
        {
            return "Test Sertifikası";
        }

        return "Dijital Sertifika";
    }

    private Entry BuildEntry(
        Guid tenantId,
        string userId,
        WebSigningSource source,
        string? storeLocation,
        string? bridgeUrl,
        X509Certificate2 cert,
        X509Certificate2? ownedCert,
        DateTimeOffset now,
        DateTimeOffset? verifiedAt) => new()
    {
        TenantId = tenantId,
        UserId = userId,
        Source = source,
        StoreLocation = storeLocation,
        BridgeUrl = bridgeUrl,
        Subject = cert.Subject,
        CommonName = ExtractCommonName(cert.Subject),
        Issuer = cert.Issuer,
        SerialNumber = cert.SerialNumber ?? string.Empty,
        Thumbprint = NormalizeThumbprint(cert.Thumbprint),
        OwnerTaxId = XadesSigner.OwnerTaxId(cert),
        Category = ClassifyCertificate(cert.Subject, cert.Issuer),
        ValidFrom = new DateTimeOffset(cert.NotBefore.ToUniversalTime(), TimeSpan.Zero),
        ValidTo = new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero),
        ConnectedAt = now,
        LastVerifiedAt = verifiedAt,
        LastUsedAt = now,
        InMemoryCertificate = ownedCert,
    };

    private Entry? TryGetActive(Guid tenantId, string userId)
    {
        if (!_sessions.TryGetValue((tenantId, userId), out var entry))
        {
            return null;
        }

        if (clock.UtcNow - entry.LastUsedAt > IdleTimeout)
        {
            if (_sessions.TryRemove((tenantId, userId), out var expired))
            {
                expired.Dispose();
            }

            return null;
        }

        return entry;
    }

    private void Replace(Guid tenantId, string userId, Entry entry)
    {
        if (_sessions.TryRemove((tenantId, userId), out var old))
        {
            old.Dispose();
        }

        _sessions[(tenantId, userId)] = entry;
    }

    private static SigningMode ResolveSigningMode(WebSigningSource source) => source switch
    {
        WebSigningSource.DevSelfSigned => SigningMode.DevSelfSigned,
        _ => SigningMode.WindowsStore,
    };

    private static string NormalizeThumbprint(string? thumbprint) =>
        (thumbprint ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    public void Dispose()
    {
        foreach (var kv in _sessions.ToArray())
        {
            if (_sessions.TryRemove(kv.Key, out var entry))
            {
                entry.Dispose();
            }
        }
    }
}
