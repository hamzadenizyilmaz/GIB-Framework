using System.Formats.Asn1;
using System.Net.Http.Headers;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GIBFramework.Services.Signing;

public enum RevocationState
{
    NotChecked,
    Good,
    Revoked,
    Unknown,
}

public sealed record OcspResult(RevocationState State, DateTimeOffset ThisUpdate, DateTimeOffset? NextUpdate, DateTimeOffset? RevokedAt);

public static class OcspClient
{
    private const string Sha1Oid = "1.3.14.3.2.26";
    private const string NonceOid = "1.3.6.1.5.5.7.48.1.2";
    private const string BasicResponseOid = "1.3.6.1.5.5.7.48.1.1";
    private const string ResponderUsageOid = "1.3.6.1.5.5.7.3.9";
    private static readonly Asn1Tag Context0 = new(TagClass.ContextSpecific, 0, isConstructed: true);
    private static readonly Asn1Tag Context1 = new(TagClass.ContextSpecific, 1, isConstructed: true);
    private static readonly Asn1Tag Context2 = new(TagClass.ContextSpecific, 2, isConstructed: true);

    public static async Task<OcspResult> QueryAsync(HttpClient client, Uri responder, X509Certificate2 certificate, X509Certificate2 issuer, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        var nonce = RandomNumberGenerator.GetBytes(16);
        using var content = new ByteArrayContent(CreateRequest(certificate, issuer, nonce));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/ocsp-request");
        using var response = await client.PostAsync(responder, content, ct);
        response.EnsureSuccessStatusCode();
        return Read(await response.Content.ReadAsByteArrayAsync(ct), certificate, issuer, nonce, now);
    }

    internal static byte[] CreateRequest(X509Certificate2 certificate, X509Certificate2 issuer, byte[] nonce)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence())
        {
            using (writer.PushSequence())
            using (writer.PushSequence())
            {
                WriteCertificateId(writer, certificate, issuer);
            }

            using (writer.PushSequence(Context2))
            using (writer.PushSequence())
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier(NonceOid);
                var value = new AsnWriter(AsnEncodingRules.DER);
                value.WriteOctetString(nonce);
                writer.WriteOctetString(value.Encode());
            }
        }

        return writer.Encode();
    }

    internal static void WriteCertificateId(AsnWriter writer, X509Certificate2 certificate, X509Certificate2 issuer)
    {
        using (writer.PushSequence())
        {
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier(Sha1Oid);
                writer.WriteNull();
            }

            writer.WriteOctetString(NameHash(issuer));
            writer.WriteOctetString(KeyHash(issuer));
            writer.WriteInteger(certificate.SerialNumberBytes.Span);
        }
    }

#pragma warning disable CA5350
    private static byte[] NameHash(X509Certificate2 issuer) => SHA1.HashData(issuer.SubjectName.RawData);

    internal static byte[] KeyHash(X509Certificate2 certificate) => SHA1.HashData(certificate.PublicKey.EncodedKeyValue.RawData);
#pragma warning restore CA5350

    internal static OcspResult Read(byte[] raw, X509Certificate2 certificate, X509Certificate2 issuer, byte[] nonce, DateTimeOffset now)
    {
        var outer = new AsnReader(raw, AsnEncodingRules.DER).ReadSequence();
        var status = outer.ReadEnumeratedBytes().Span[0];
        if (status != 0) throw new CryptographicException($"OCSP sunucusu isteği yanıtlamadı (durum {status})");
        var bytes = outer.ReadSequence(Context0).ReadSequence();
        if (bytes.ReadObjectIdentifier() != BasicResponseOid) throw new CryptographicException("OCSP yanıt türü desteklenmiyor");
        var basic = new AsnReader(bytes.ReadOctetString(), AsnEncodingRules.DER).ReadSequence();
        var signedData = basic.PeekEncodedValue().ToArray();
        var data = basic.ReadSequence();
        var algorithm = basic.ReadSequence().ReadObjectIdentifier();
        var signature = basic.ReadBitString(out _);
        VerifySigner(basic, issuer, algorithm, signedData, signature, now);

        if (data.PeekTag().HasSameClassAndValue(Context0)) data.ReadEncodedValue();
        data.ReadEncodedValue();
        data.ReadGeneralizedTime();
        var responses = data.ReadSequence();
        OcspResult? result = null;
        while (responses.HasData)
        {
            var single = responses.ReadSequence();
            if (!Matches(single.ReadSequence(), certificate, issuer)) continue;
            var tag = single.PeekTag();
            RevocationState state;
            DateTimeOffset? revokedAt = null;
            if (tag.HasSameClassAndValue(Context1))
            {
                state = RevocationState.Revoked;
                revokedAt = single.ReadSequence(Context1).ReadGeneralizedTime();
            }
            else
            {
                state = tag.HasSameClassAndValue(Context0) ? RevocationState.Good : RevocationState.Unknown;
                single.ReadEncodedValue();
            }

            var thisUpdate = single.ReadGeneralizedTime();
            DateTimeOffset? nextUpdate = single.HasData && single.PeekTag().HasSameClassAndValue(Context0) ? single.ReadSequence(Context0).ReadGeneralizedTime() : null;
            if (thisUpdate > now.AddMinutes(5) || nextUpdate < now.AddMinutes(-5) || (nextUpdate is null && thisUpdate < now.AddDays(-1)))
                throw new CryptographicException("OCSP yanıtının süresi uygun değil");
            result = new OcspResult(state, thisUpdate, nextUpdate, revokedAt);
            break;
        }

        if (data.HasData && data.PeekTag().HasSameClassAndValue(Context1) && ReadNonce(data.ReadSequence(Context1)) is { } returned && !returned.AsSpan().SequenceEqual(nonce))
            throw new CryptographicException("OCSP yanıtı bu isteğe ait değil");
        return result ?? throw new CryptographicException("OCSP yanıtında sertifika bulunamadı");
    }

    private static void VerifySigner(AsnReader basic, X509Certificate2 issuer, string algorithm, byte[] data, byte[] signature, DateTimeOffset now)
    {
        if (CertificateEvidenceSource.VerifySignature(issuer, algorithm, data, signature)) return;
        if (basic.HasData && basic.PeekTag().HasSameClassAndValue(Context0))
        {
            var certificates = basic.ReadSequence(Context0).ReadSequence();
            while (certificates.HasData)
            {
                using var responder = X509CertificateLoader.LoadCertificate(certificates.ReadEncodedValue().Span);
                if (now < responder.NotBefore || now > responder.NotAfter
                    || !responder.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(e => e.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value == ResponderUsageOid))
                    || !CertificateEvidenceSource.IsIssuedBy(responder, issuer)) continue;
                if (CertificateEvidenceSource.VerifySignature(responder, algorithm, data, signature)) return;
            }
        }

        throw new CryptographicException("OCSP yanıtının imzası sertifikayı verene bağlanmıyor");
    }

    private static bool Matches(AsnReader id, X509Certificate2 certificate, X509Certificate2 issuer)
    {
        if (id.ReadSequence().ReadObjectIdentifier() != Sha1Oid) return false;
        return id.ReadOctetString().AsSpan().SequenceEqual(NameHash(issuer)) && id.ReadOctetString().AsSpan().SequenceEqual(KeyHash(issuer))
            && id.ReadInteger() == new BigInteger(certificate.SerialNumberBytes.Span, isUnsigned: false, isBigEndian: true);
    }

    private static byte[]? ReadNonce(AsnReader wrapper)
    {
        var extensions = wrapper.ReadSequence();
        while (extensions.HasData)
        {
            var extension = extensions.ReadSequence();
            var oid = extension.ReadObjectIdentifier();
            if (extension.PeekTag().HasSameClassAndValue(Asn1Tag.Boolean)) extension.ReadBoolean();
            var value = extension.ReadOctetString();
            if (oid == NonceOid) return new AsnReader(value, AsnEncodingRules.DER).ReadOctetString();
        }

        return null;
    }
}
