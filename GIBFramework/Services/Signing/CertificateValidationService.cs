using System.Collections.Concurrent;
using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GIBFramework.Services.Signing;

public sealed record CertificateReport(
    string Subject,
    string Thumbprint,
    string Algorithm,
    string? OwnerTaxId,
    bool? MatchesTaxId,
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo,
    bool InValidityPeriod,
    bool ChainTrusted,
    RevocationState Revocation,
    string? RevocationSource,
    DateTimeOffset CheckedAt,
    IReadOnlyList<string> Problems)
{
    public bool Usable => Problems.Count == 0;
}

public sealed class CertificateValidationService(IHttpClientFactory http, SigningOptions options, IClock clock, CertificateEvidenceSource evidence)
{
    public const string HttpClientName = "CertificateStatus";

    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(30);
    private readonly ConcurrentDictionary<string, (RevocationState State, string Source, DateTimeOffset At)> _revocations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte[]> _issuers = new(StringComparer.Ordinal);

    public async Task<CertificateReport> ValidateAsync(X509Certificate2 certificate, string? taxId, CancellationToken ct, X509Certificate2Collection? extra = null)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var now = clock.UtcNow;
        var problems = new List<string>();
        var inPeriod = now >= certificate.NotBefore && now <= certificate.NotAfter;
        if (!inPeriod) problems.Add(now > certificate.NotAfter ? "Sertifikanın süresi dolmuş." : "Sertifikanın geçerlilik süresi henüz başlamadı.");
        var algorithm = "Bilinmiyor";
        try
        {
            algorithm = SigningAlgorithms.Describe(certificate);
            using var key = SigningAlgorithms.PublicKey(certificate);
            _ = SigningAlgorithms.SignatureMethod(key);
        }
        catch (DomainException ex)
        {
            problems.Add(ex.Message);
        }

        if (certificate.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault() is { } usage
            && (usage.KeyUsages & (X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation)) == 0)
            problems.Add("Sertifika elektronik imza için düzenlenmemiş (şifreleme sertifikası seçilmiş olabilir).");
        var owner = XadesSigner.OwnerTaxId(certificate);
        bool? matches = string.IsNullOrWhiteSpace(taxId) ? null : owner == taxId;
        if (matches == false) problems.Add(owner is null ? "Sertifikada VKN/TCKN bulunmuyor." : "Sertifikadaki VKN/TCKN firma ile eşleşmiyor.");

        var chain = await BuildChainAsync(certificate, extra ?? [], ct);
        var root = chain[^1];
        var trusted = root.SubjectName.RawData.AsSpan().SequenceEqual(root.IssuerName.RawData)
            && options.Trusts(root);
        var (state, source) = (RevocationState.NotChecked, (string?)null);
        if (!trusted)
        {
            problems.Add("Sertifika zinciri güvenilen bir köke bağlanmıyor. Kök sertifikanın SHA-256 özetini Signing:TrustedRootSha256 ayarına ekleyin.");
        }
        else if (inPeriod)
        {
            foreach (var (child, issuer) in chain.Zip(chain.Skip(1)))
            {
                var checkedState = await RevocationAsync(child, issuer, ct);
                if (child == chain[0] || checkedState.State != RevocationState.Good) (state, source) = checkedState;
                if (state != RevocationState.Good) break;
            }

            if (state == RevocationState.Revoked) problems.Add("Sertifika veya onu veren ara sertifika iptal edilmiş ya da askıya alınmış.");
            else if (state != RevocationState.Good) problems.Add("Sertifikanın iptal durumu doğrulanamadı. Sunucunun Kamu SM OCSP ve iptal listesi adreslerine çıkışını denetleyin.");
        }

        return new CertificateReport(certificate.Subject, certificate.Thumbprint, algorithm, owner, matches, certificate.NotBefore.ToUniversalTime(), certificate.NotAfter.ToUniversalTime(),
            inPeriod, trusted, state, source, now, problems);
    }

    private async Task<List<X509Certificate2>> BuildChainAsync(X509Certificate2 certificate, X509Certificate2Collection extra, CancellationToken ct)
    {
        for (var depth = 0; ; depth++)
        {
            using var builder = new X509Chain();
            builder.ChainPolicy.DisableCertificateDownloads = true;
            builder.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            builder.ChainPolicy.VerificationTime = certificate.NotAfter < clock.UtcNow ? certificate.NotAfter.AddMinutes(-1) : clock.UtcNow.LocalDateTime;
            builder.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
            builder.ChainPolicy.ExtraStore.AddRange(extra);
            builder.ChainPolicy.ExtraStore.AddRange(evidence.Authorities);
            builder.Build(certificate);
            List<X509Certificate2> chain = [.. builder.ChainElements.Select(e => X509CertificateLoader.LoadCertificate(e.Certificate.RawData))];
            if (chain.Count == 0) chain = [X509CertificateLoader.LoadCertificate(certificate.RawData)];
            var last = chain[^1];
            if (depth == 4 || last.SubjectName.RawData.AsSpan().SequenceEqual(last.IssuerName.RawData) || await IssuerAsync(last, ct) is not { } issuer) return chain;
            extra = [.. extra, issuer];
        }
    }

    private async Task<X509Certificate2?> IssuerAsync(X509Certificate2 certificate, CancellationToken ct)
    {
        foreach (var uri in AuthorityInformation(certificate, ocsp: false))
        {
            try
            {
                if (!_issuers.TryGetValue(uri.AbsoluteUri, out var raw))
                {
                    using var client = http.CreateClient(HttpClientName);
                    raw = await client.GetByteArrayAsync(uri, ct);
                }

                var issuer = X509CertificateLoader.LoadCertificate(raw);
                if (!CertificateEvidenceSource.IsIssuedBy(certificate, issuer)) continue;
                _issuers[uri.AbsoluteUri] = raw;
                return issuer;
            }
            catch (Exception ex) when (IsNetworkOrFormat(ex, ct))
            {
            }
        }

        return null;
    }

    private async Task<(RevocationState State, string? Source)> RevocationAsync(X509Certificate2 certificate, X509Certificate2 issuer, CancellationToken ct)
    {
        var key = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        if (_revocations.TryGetValue(key, out var cached) && clock.UtcNow - cached.At < CacheTime) return (cached.State, cached.Source);
        foreach (var uri in AuthorityInformation(certificate, ocsp: true))
        {
            try
            {
                using var client = http.CreateClient(HttpClientName);
                var result = await OcspClient.QueryAsync(client, uri, certificate, issuer, clock.UtcNow, ct);
                if (result.State is RevocationState.Good or RevocationState.Revoked) return Remember(key, result.State, "OCSP");
            }
            catch (Exception ex) when (IsNetworkOrFormat(ex, ct))
            {
            }
        }

        foreach (var url in CertificateEvidenceSource.DistributionPoints(certificate))
        {
            try
            {
                using var client = http.CreateClient(HttpClientName);
                evidence.Read(await client.GetByteArrayAsync(new Uri(url), ct), certificate, issuer);
                return Remember(key, RevocationState.Good, "CRL");
            }
            catch (ForbiddenOperationException)
            {
                return Remember(key, RevocationState.Revoked, "CRL");
            }
            catch (Exception ex) when (IsNetworkOrFormat(ex, ct))
            {
            }
        }

        return (RevocationState.Unknown, null);
    }

    private (RevocationState, string) Remember(string key, RevocationState state, string source)
    {
        _revocations[key] = (state, source, clock.UtcNow);
        return (state, source);
    }

    private static bool IsNetworkOrFormat(Exception ex, CancellationToken ct) => ex is HttpRequestException or CryptographicException or AsnContentException or InvalidOperationException or FormatException
        || (ex is OperationCanceledException && !ct.IsCancellationRequested);

    private static List<Uri> AuthorityInformation(X509Certificate2 certificate, bool ocsp)
    {
        if (certificate.Extensions["1.3.6.1.5.5.7.1.1"] is not { } extension) return [];
        var parsed = extension as X509AuthorityInformationAccessExtension ?? new X509AuthorityInformationAccessExtension(extension.RawData);
        return [.. (ocsp ? parsed.EnumerateOcspUris() : parsed.EnumerateCAIssuersUris())
            .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri : null).OfType<Uri>().Where(u => u.Scheme is "http" or "https")];
    }
}
