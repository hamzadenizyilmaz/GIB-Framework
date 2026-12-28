using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;

namespace GIBFramework.Services.Signing;

public static class SigningAlgorithms
{
    public const string EcdsaSha256Url = "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256";
    public const string EcdsaSha384Url = "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha384";
    public const string EcdsaSha512Url = "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha512";

    static SigningAlgorithms()
    {
        CryptoConfig.AddAlgorithm(typeof(EcdsaSha256Description), EcdsaSha256Url);
        CryptoConfig.AddAlgorithm(typeof(EcdsaSha384Description), EcdsaSha384Url);
        CryptoConfig.AddAlgorithm(typeof(EcdsaSha512Description), EcdsaSha512Url);
    }

    public static string SignatureMethod(AsymmetricAlgorithm key) => key switch
    {
        RSA { KeySize: >= 2048 } => SignedXml.XmlDsigRSASHA256Url,
        ECDsa { KeySize: 256 } => EcdsaSha256Url,
        ECDsa { KeySize: 384 } => EcdsaSha384Url,
        ECDsa { KeySize: 521 } => EcdsaSha512Url,
        _ => throw new DomainException("SIGN_KEY_UNSUPPORTED", "Sertifikanın anahtar türü veya boyu desteklenmiyor. RSA 2048 ve üzeri ya da EC 256/384/521 gerekir."),
    };

    public static HashAlgorithmName Hash(AsymmetricAlgorithm key) => SignatureMethod(key) switch
    {
        EcdsaSha384Url => HashAlgorithmName.SHA384,
        EcdsaSha512Url => HashAlgorithmName.SHA512,
        _ => HashAlgorithmName.SHA256,
    };

    public static AsymmetricAlgorithm PublicKey(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return (AsymmetricAlgorithm?)certificate.GetRSAPublicKey() ?? certificate.GetECDsaPublicKey()
            ?? throw new DomainException("SIGN_NO_PUBLIC_KEY", "Sertifikanın genel anahtarı okunamadı.");
    }

    public static string Describe(X509Certificate2 certificate)
    {
        using var key = PublicKey(certificate);
        return key is ECDsa ? $"EC P-{key.KeySize}" : $"RSA {key.KeySize}";
    }

    public static byte[] Sign(AsymmetricAlgorithm key, byte[] data) => key switch
    {
        RSA rsa => rsa.SignData(data, Hash(rsa), RSASignaturePadding.Pkcs1),
        ECDsa ec => ec.SignData(data, Hash(ec)),
        _ => throw new NotSupportedException(),
    };

    public static bool Verify(X509Certificate2 certificate, byte[] data, byte[] signature)
    {
        using var key = PublicKey(certificate);
        return key switch
        {
            RSA rsa => rsa.VerifyData(data, signature, Hash(rsa), RSASignaturePadding.Pkcs1),
            ECDsa ec => ec.VerifyData(data, signature, Hash(ec)),
            _ => false,
        };
    }

    public static void Probe(SigningCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        var challenge = RandomNumberGenerator.GetBytes(32);
        byte[] signature;
        try
        {
            signature = Sign(credential.Key, challenge);
        }
        catch (CryptographicException ex)
        {
            throw new DomainException("SIGN_TOKEN_ERROR", "Akıllı kart / E-İmza imzalama doğrulaması başarısız (PIN iptal edilmiş veya kart çıkarılmış olabilir): " + ex.Message);
        }

        if (!Verify(credential.Certificate, challenge, signature))
            throw new DomainException("SIGN_VERIFY_FAILED", "Üretilen test imzası sertifika genel anahtarıyla doğrulanamadı.");
    }

    public static byte[] ToXmlSignature(X509Certificate2 certificate, byte[] signature)
    {
        ArgumentNullException.ThrowIfNull(signature);
        using var key = PublicKey(certificate);
        var field = (key.KeySize + 7) / 8;
        if (key is not ECDsa || signature.Length == field * 2) return signature;
        try
        {
            var pair = new AsnReader(signature, AsnEncodingRules.DER).ReadSequence();
            var output = new byte[field * 2];
            foreach (var offset in new[] { 0, field })
            {
                var value = pair.ReadIntegerBytes().Span.TrimStart((byte)0);
                value.CopyTo(output.AsSpan(offset + field - value.Length, value.Length));
            }

            return output;
        }
        catch (Exception ex) when (ex is AsnContentException or ArgumentException)
        {
            throw new ValidationFailedException("ESIGN_PAYLOAD_INVALID", "İmza değeri sertifikanın anahtar türüyle uyuşmuyor.", []);
        }
    }

    public abstract class EcdsaDescription : SignatureDescription
    {
        private readonly HashAlgorithmName _hash;

        protected EcdsaDescription(HashAlgorithmName hash)
        {
            _hash = hash;
            KeyAlgorithm = typeof(ECDsa).AssemblyQualifiedName;
        }

        public override HashAlgorithm CreateDigest() =>
            _hash == HashAlgorithmName.SHA256 ? SHA256.Create() : _hash == HashAlgorithmName.SHA384 ? SHA384.Create() : SHA512.Create();

        public override AsymmetricSignatureFormatter CreateFormatter(AsymmetricAlgorithm key) => new Formatter((ECDsa)key);

        public override AsymmetricSignatureDeformatter CreateDeformatter(AsymmetricAlgorithm key) => new Deformatter((ECDsa)key);

        private sealed class Formatter(ECDsa key) : AsymmetricSignatureFormatter
        {
            private ECDsa _key = key;

            public override void SetKey(AsymmetricAlgorithm key) => _key = (ECDsa)key;

            public override void SetHashAlgorithm(string strName) { }

            public override byte[] CreateSignature(byte[] rgbHash) => _key.SignHash(rgbHash);
        }

        private sealed class Deformatter(ECDsa key) : AsymmetricSignatureDeformatter
        {
            private ECDsa _key = key;

            public override void SetKey(AsymmetricAlgorithm key) => _key = (ECDsa)key;

            public override void SetHashAlgorithm(string strName) { }

            public override bool VerifySignature(byte[] rgbHash, byte[] rgbSignature) => _key.VerifyHash(rgbHash, rgbSignature);
        }
    }

    public sealed class EcdsaSha256Description() : EcdsaDescription(HashAlgorithmName.SHA256);

    public sealed class EcdsaSha384Description() : EcdsaDescription(HashAlgorithmName.SHA384);

    public sealed class EcdsaSha512Description() : EcdsaDescription(HashAlgorithmName.SHA512);
}
