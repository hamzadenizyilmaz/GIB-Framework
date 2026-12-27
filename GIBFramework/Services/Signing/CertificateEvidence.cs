using System.Collections.Concurrent;
using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GIBFramework.Services.Signing;

public sealed record RevocationList(byte[] Raw, X500DistinguishedName Issuer, DateTimeOffset ThisUpdate, DateTimeOffset? NextUpdate, BigInteger? Number);

/// <summary>Bir sertifikanın kök dahil zinciri ve o anda geçerli iptal listeleri.</summary>
public sealed record CertificateEvidence(IReadOnlyList<X509Certificate2> Chain, IReadOnlyList<RevocationList> Lists);

public interface ICertificateEvidenceSource
{
    Task<CertificateEvidence> CollectAsync(X509Certificate2 certificate, X509Certificate2Collection extra, CancellationToken ct);
}

/// <summary>
/// Uzun dönemli imza için zinciri kurar ve sertifikaların SİL dağıtım noktalarındaki listeleri indirip doğrular.
/// Zincirin kökü Signing:TrustedRootSha256 içinde olmalıdır; yalnız geliştirme ortamında bu koşul ve iptal listesi aranmaz.
/// </summary>
public sealed class CertificateEvidenceSource(IHttpClientFactory http, SigningOptions options, IClock clock, IHostEnvironment host) : ICertificateEvidenceSource
{
    /// <summary>Windows deposuna ek olarak zincir kurarken bakılan ara ve kök sertifikalar; güven yine sabitlenmiş kök özetinden gelir.</summary>
    internal X509Certificate2Collection Authorities { get; } = [];

    private readonly ConcurrentDictionary<string, byte[]> _cache = new(StringComparer.Ordinal);

    public async Task<CertificateEvidence> CollectAsync(X509Certificate2 certificate, X509Certificate2Collection extra, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(extra);
        var chain = BuildChain(certificate, extra);
        var root = chain[^1];
        var rooted = root.SubjectName.RawData.AsSpan().SequenceEqual(root.IssuerName.RawData);
        var trusted = rooted && options.TrustedRootSha256.Contains(root.GetCertHashString(HashAlgorithmName.SHA256), StringComparer.OrdinalIgnoreCase);
        if (!trusted)
        {
            return host.IsDevelopment()
                ? new CertificateEvidence(chain, [])
                : throw new ValidationFailedException("EARSIV_CERTIFICATE_CHAIN",
                    $"'{Name(certificate)}' sertifikasının zinciri güvenilen bir köke bağlanmıyor. Ara ve kök sertifikaları sunucuya yükleyip kökün SHA-256 özetini güvenilen köklere ekleyin.", []);
        }

        var lists = new List<RevocationList>();
        for (var i = 0; i < chain.Count - 1; i++)
        {
            lists.Add(await RevocationListAsync(chain[i], chain[i + 1], ct));
        }
        return new CertificateEvidence(chain, [.. lists.DistinctBy(l => Convert.ToHexString(SHA256.HashData(l.Raw)))]);
    }

    private List<X509Certificate2> BuildChain(X509Certificate2 certificate, X509Certificate2Collection extra)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = clock.UtcNow.UtcDateTime;
        // Kök güveni aşağıda sabitlenmiş özetle denetlenir; Windows deposunda bulunması tek başına yeterli sayılmaz.
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
        chain.ChainPolicy.ExtraStore.AddRange(extra);
        chain.ChainPolicy.ExtraStore.AddRange(Authorities);
        if (!chain.Build(certificate) && !host.IsDevelopment())
        {
            throw new ValidationFailedException("EARSIV_CERTIFICATE_CHAIN", $"'{Name(certificate)}' sertifikası geçerli değil: "
                + string.Join(" ", chain.ChainStatus.Select(s => s.StatusInformation.Trim()).Distinct()), []);
        }
        return [.. chain.ChainElements.Select(e => X509CertificateLoader.LoadCertificate(e.Certificate.RawData))];
    }

    private async Task<RevocationList> RevocationListAsync(X509Certificate2 certificate, X509Certificate2 issuer, CancellationToken ct)
    {
        var urls = DistributionPoints(certificate);
        if (urls.Count == 0)
        {
            throw new ValidationFailedException("EARSIV_REVOCATION_UNAVAILABLE", $"'{Name(certificate)}' sertifikasında iptal listesi adresi yok; uzun dönemli imza oluşturulamıyor.", []);
        }

        string? problem = null;
        foreach (var url in urls)
        {
            try
            {
                if (_cache.TryGetValue(url, out var cached) && Read(cached, certificate, issuer) is { NextUpdate: { } next } fresh && next > clock.UtcNow.AddMinutes(10))
                {
                    return fresh;
                }

                using var client = http.CreateClient(TimestampService.HttpClientName);
                var raw = await client.GetByteArrayAsync(new Uri(url), ct);
                var list = Read(raw, certificate, issuer);
                _cache[url] = raw;
                return list;
            }
            catch (Exception ex) when (ex is HttpRequestException or CryptographicException or AsnContentException
                || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                problem = ex.Message;
            }
        }
        throw new ProviderUnavailableException($"'{Name(certificate)}' sertifikasının iptal listesi alınamadı veya doğrulanamadı: {problem}");
    }

    /// <summary>RFC 5280 CertificateList: imza, veren, geçerlilik ve sertifikanın iptal durumu denetlenir.</summary>
    internal RevocationList Read(byte[] raw, X509Certificate2 certificate, X509Certificate2 issuer)
    {
        if (raw.AsSpan().StartsWith("-----BEGIN"u8))
        {
            var pem = System.Text.Encoding.ASCII.GetString(raw);
            raw = Convert.FromBase64String(pem[PemEncoding.Find(pem).Base64Data]);
        }

        var outer = new AsnReader(raw, AsnEncodingRules.DER).ReadSequence();
        var tbs = outer.PeekEncodedValue();
        var body = outer.ReadSequence();
        var algorithm = outer.ReadSequence().ReadObjectIdentifier();
        var signature = outer.ReadBitString(out _);
        if (!VerifySignature(issuer, algorithm, tbs.Span, signature)) throw new CryptographicException("iptal listesinin imzası sertifikayı verene ait değil");

        if (body.PeekTag().HasSameClassAndValue(Asn1Tag.Integer)) body.ReadInteger();
        body.ReadSequence();
        var name = new X500DistinguishedName(body.ReadEncodedValue().Span);
        if (!name.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData)) throw new CryptographicException("iptal listesi başka bir verene ait");
        var thisUpdate = ReadTime(body);
        DateTimeOffset? nextUpdate = body.HasData && IsTime(body.PeekTag()) ? ReadTime(body) : null;
        if (thisUpdate > clock.UtcNow.AddMinutes(5) || nextUpdate <= clock.UtcNow) throw new CryptographicException("iptal listesinin geçerlilik süresi uygun değil");

        var serial = new BigInteger(certificate.SerialNumberBytes.Span, isUnsigned: true, isBigEndian: true);
        if (body.HasData && body.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence))
        {
            var revoked = body.ReadSequence();
            while (revoked.HasData)
            {
                if (revoked.ReadSequence().ReadInteger() == serial)
                {
                    throw new ForbiddenOperationException("EARSIV_CERTIFICATE_REVOKED", $"'{Name(certificate)}' sertifikası iptal edilmiş; rapor imzalanmadı.");
                }
            }
        }

        BigInteger? number = null;
        var extensionsTag = new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true);
        if (body.HasData && body.PeekTag().HasSameClassAndValue(extensionsTag))
        {
            var extensions = body.ReadSequence(extensionsTag).ReadSequence();
            while (extensions.HasData)
            {
                var extension = extensions.ReadSequence();
                var oid = extension.ReadObjectIdentifier();
                var critical = extension.PeekTag().HasSameClassAndValue(Asn1Tag.Boolean) && extension.ReadBoolean();
                var value = extension.ReadOctetString();
                if (oid == "2.5.29.20") number = new AsnReader(value, AsnEncodingRules.DER).ReadInteger();
                else if (oid == "2.5.29.27") throw new CryptographicException("fark listesi tek başına kullanılamaz");
                else if (critical && oid != "2.5.29.28") throw new CryptographicException($"iptal listesinde desteklenmeyen kritik uzantı var ({oid})");
            }
        }
        return new RevocationList(raw, name, thisUpdate, nextUpdate, number);
    }

    private static bool VerifySignature(X509Certificate2 issuer, string algorithm, ReadOnlySpan<byte> data, byte[] signature)
    {
        var hash = algorithm switch
        {
            "1.2.840.113549.1.1.11" or "1.2.840.10045.4.3.2" => HashAlgorithmName.SHA256,
            "1.2.840.113549.1.1.12" or "1.2.840.10045.4.3.3" => HashAlgorithmName.SHA384,
            "1.2.840.113549.1.1.13" or "1.2.840.10045.4.3.4" => HashAlgorithmName.SHA512,
            _ => throw new CryptographicException($"iptal listesinin imza algoritması desteklenmiyor ({algorithm})"),
        };
        if (algorithm.StartsWith("1.2.840.113549", StringComparison.Ordinal))
        {
            using var rsa = issuer.GetRSAPublicKey();
            return rsa?.VerifyData(data, signature, hash, RSASignaturePadding.Pkcs1) == true;
        }
        using var ec = issuer.GetECDsaPublicKey();
        return ec?.VerifyData(data, signature, hash, DSASignatureFormat.Rfc3279DerSequence) == true;
    }

    private static List<string> DistributionPoints(X509Certificate2 certificate)
    {
        var urls = new List<string>();
        if (certificate.Extensions["2.5.29.31"] is not { } extension) return urls;
        var points = new AsnReader(extension.RawData, AsnEncodingRules.DER).ReadSequence();
        var context0 = new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true);
        while (points.HasData)
        {
            var point = points.ReadSequence();
            if (!point.HasData || !point.PeekTag().HasSameClassAndValue(context0)) continue;
            var name = point.ReadSequence(context0);
            if (!name.HasData || !name.PeekTag().HasSameClassAndValue(context0)) continue;
            var general = name.ReadSequence(context0);
            while (general.HasData)
            {
                var uriTag = new Asn1Tag(TagClass.ContextSpecific, 6);
                if (!general.PeekTag().HasSameClassAndValue(uriTag))
                {
                    general.ReadEncodedValue();
                    continue;
                }
                var url = general.ReadCharacterString(UniversalTagNumber.IA5String, uriTag);
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") urls.Add(url);
            }
        }
        return urls;
    }

    private static bool IsTime(Asn1Tag tag) => tag.HasSameClassAndValue(Asn1Tag.UtcTime) || tag.HasSameClassAndValue(Asn1Tag.GeneralizedTime);

    private static DateTimeOffset ReadTime(AsnReader reader) =>
        reader.PeekTag().HasSameClassAndValue(Asn1Tag.UtcTime) ? reader.ReadUtcTime() : reader.ReadGeneralizedTime();

    private static string Name(X509Certificate2 certificate) => certificate.GetNameInfo(X509NameType.SimpleName, false);
}
