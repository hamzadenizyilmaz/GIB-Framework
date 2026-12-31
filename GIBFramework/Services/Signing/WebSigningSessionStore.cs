using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GIBFramework.Infrastructure.Signing;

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
    string Algorithm,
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
    DateTimeOffset ValidTo,
    byte[]? Certificate = null);

public sealed class WebSigningSessionStore(IClock clock) : IDisposable
{
    private readonly ISigningProvider windows = new WindowsSigningProvider();
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);

    internal WebSigningSessionStore(IClock clock, ISigningProvider windows) : this(clock) => this.windows = windows;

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
        public byte[]? BridgeCertificate { get; init; }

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

    public bool TryOpen(Guid tenantId, string userId, out SigningCredential credential)
    {
        credential = null!;
        if (TryGetActive(tenantId, userId) is not { } entry) return false;
        entry.LastUsedAt = clock.UtcNow;
        credential = Open(entry);
        return true;
    }

    public bool TryGetPublicCertificate(Guid tenantId, string userId, out X509Certificate2 certificate)
    {
        certificate = null!;
        if (TryGetActive(tenantId, userId) is not { Source: WebSigningSource.LocalBridge, BridgeCertificate: { } raw }) return false;
        certificate = X509CertificateLoader.LoadCertificate(raw);
        return true;
    }

    private SigningCredential Open(Entry entry) => entry.Source switch
    {
        WebSigningSource.LocalBridge => throw new DomainException(
            "SIGN_USE_LOCAL_BRIDGE",
            "Aktif E-İmza / Mali Mühür bağlantınız kendi bilgisayarınızdaki köprü üzerindedir. İmzalama köprü üzerinden gerçekleştirilir."),
        WebSigningSource.WindowsStore => windows.Open(new SigningKeyReference(SigningMode.WindowsStore, entry.Thumbprint, entry.StoreLocation ?? nameof(StoreLocation.CurrentUser))),
        _ => SigningCredential.FromCertificate(entry.InMemoryCertificate ?? throw new DomainException("ESIGN_NOT_CONNECTED", "Sertifika oturumu geçersiz; yeniden bağlanın.")),
    };

    public WebSigningSessionView ConnectWindowsStore(
        Guid tenantId,
        string userId,
        string thumbprint,
        string storeLocation,
        bool verifyPrivateKey,
        string? tenantTaxId,
        bool allowForeignOwner = false)
    {
        var cleanThumbprint = NormalizeThumbprint(thumbprint);
        if (cleanThumbprint.Length < 16)
        {
            throw new ValidationFailedException("ESIGN_THUMBPRINT", "Geçerli bir sertifika parmak izi seçin.", []);
        }

        var normalizedLoc = string.IsNullOrWhiteSpace(storeLocation) ? nameof(StoreLocation.CurrentUser) : storeLocation.Trim();
        using var credential = windows.Open(new SigningKeyReference(SigningMode.WindowsStore, cleanThumbprint, normalizedLoc));
        var cert = credential.Certificate;
        if (!allowForeignOwner && (string.IsNullOrWhiteSpace(tenantTaxId) || XadesSigner.OwnerTaxId(cert) != tenantTaxId))
        {
            throw new ForbiddenOperationException("SIGN_CERT_TAXID_MISMATCH", "Bu sertifika firmanıza ait değil. Firmanızın VKN/TCKN bilgisini taşıyan mali mühür veya e-imza sertifikasını seçin.");
        }

        DateTimeOffset? verifiedAt = null;
        if (verifyPrivateKey)
        {
            SigningAlgorithms.Probe(credential);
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

            using (var credential = SigningCredential.FromCertificate(cert)) SigningAlgorithms.Probe(credential);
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

        if (reg.Certificate is { Length: > 0 } raw)
        {
            try
            {
                using var certificate = X509CertificateLoader.LoadCertificate(raw);
                reg = reg with
                {
                    Thumbprint = certificate.Thumbprint,
                    Subject = certificate.Subject,
                    Issuer = certificate.Issuer,
                    SerialNumber = certificate.SerialNumber,
                    OwnerTaxId = XadesSigner.OwnerTaxId(certificate),
                    ValidFrom = certificate.NotBefore,
                    ValidTo = certificate.NotAfter,
                };
            }
            catch (CryptographicException)
            {
                throw new ValidationFailedException("ESIGN_CERT_INVALID", "Köprüden gelen sertifika okunamadı.", []);
            }
        }

        var now = clock.UtcNow;
        var entry = new Entry
        {
            TenantId = tenantId,
            UserId = userId,
            BridgeCertificate = reg.Certificate,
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
        var cert = DevelopmentCertificate.Create(now);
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

        using (var credential = Open(entry)) SigningAlgorithms.Probe(credential);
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

    public IReadOnlyList<DiscoveredCertificateDto> DiscoverWindowsCertificates(string? tenantTaxId, bool includeForeignOwners = false) =>
    [
        .. new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine }
            .SelectMany(location => windows.List(new SigningKeyReference(SigningMode.WindowsStore, string.Empty, location.ToString())).Select(cert => Describe(cert, location.ToString(), tenantTaxId)))
            .Where(c => includeForeignOwners || c.MatchesTenantTaxId)
            .OrderByDescending(c => c.MatchesTenantTaxId)
            .ThenByDescending(c => c.HasPrivateKey && c.IsValidNow)
            .ThenByDescending(c => c.Category is "Mali Mühür" or "E-İmza (NES)")
            .ThenByDescending(c => c.ValidTo),
    ];

    public DiscoveredCertificateDto Describe(X509Certificate2 certificate, string location, string? tenantTaxId, bool? hasPrivateKey = null)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        using (certificate)
        {
            var now = clock.UtcNow;
            var owner = XadesSigner.OwnerTaxId(certificate);
            var validFrom = new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero);
            var validTo = new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero);
            string algorithm;
            try
            {
                algorithm = SigningAlgorithms.Describe(certificate);
            }
            catch (Exception ex) when (ex is DomainException or CryptographicException)
            {
                algorithm = "Desteklenmiyor";
            }

            return new DiscoveredCertificateDto(NormalizeThumbprint(certificate.Thumbprint), location, certificate.Subject, ExtractCommonName(certificate.Subject), certificate.Issuer, certificate.SerialNumber ?? string.Empty,
                owner, ClassifyCertificate(certificate.Subject, certificate.Issuer), algorithm, validFrom, validTo, hasPrivateKey ?? certificate.HasPrivateKey, now >= validFrom && now <= validTo,
                !string.IsNullOrWhiteSpace(tenantTaxId) && owner == tenantTaxId, Math.Max(0, (int)Math.Floor((validTo - now).TotalDays)));
        }
    }

    internal static bool IsServerCertificateVisible(SigningMode mode, X509Certificate2 certificate, string? tenantTaxId, bool platformAdmin) =>
        mode == SigningMode.DevSelfSigned || platformAdmin || (tenantTaxId is not null && XadesSigner.OwnerTaxId(certificate) == tenantTaxId);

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
