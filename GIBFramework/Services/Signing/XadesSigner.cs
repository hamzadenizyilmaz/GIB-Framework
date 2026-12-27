using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;
using GIBFramework.Services.Ubl;

namespace GIBFramework.Services.Signing;

public sealed class XadesSigner(ISigningCertificateProvider certificates, IClock clock, SigningOptions options, IHostEnvironment environment) : IXmlSigner
{
    private const string XadesNs = "http://uri.etsi.org/01903/v1.3.2#";
    private const string SignedPropertiesType = "http://uri.etsi.org/01903#SignedProperties";

    public void EnsureCertificateBelongsTo(string supplierTaxId)
    {
        // Geliştirme sertifikası kimlik taşımaz ve üretimde zaten kullanılamaz.
        if (certificates.Mode == SigningMode.DevSelfSigned) return;
        var owner = OwnerTaxId(certificates.GetSigningCertificate());
        if (owner == supplierTaxId) return;
        throw new ForbiddenOperationException(
            "SIGN_CERT_TAXID_MISMATCH",
            owner is null
                ? "İmza sertifikasında VKN/TCKN bulunmuyor; belge imzalanmadı. Firmanın kendi mali mühür veya e-imza sertifikasını yapılandırın."
                : "İmza sertifikası bu firmaya ait değil; belge imzalanmadı. Firmanın kendi mali mühür veya e-imza sertifikasını yapılandırın.");
    }

    /// <summary>Mali mühür ve nitelikli sertifikalar sahibinin VKN/TCKN bilgisini konu adının serialNumber (2.5.4.5) alanında taşır.</summary>
    internal static string? OwnerTaxId(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return certificate.SubjectName.EnumerateRelativeDistinguishedNames()
            .Where(n => !n.HasMultipleElements && n.GetSingleElementType().Value == "2.5.4.5")
            .Select(n => n.GetSingleElementValue()?.Trim())
            .FirstOrDefault(v => v is { Length: 10 or 11 } && v.All(char.IsAsciiDigit));
    }

    public XmlDocument Sign(XmlDocument document, string signatureId)
    {
        ArgumentNullException.ThrowIfNull(document);
        var cert = certificates.GetSigningCertificate();
        using var key = cert.GetRSAPrivateKey()
            ?? throw new DomainException("SIGN_NO_KEY", "İmza sertifikasının RSA özel anahtarına erişilemiyor.");

        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("inv", UblNs.Invoice.NamespaceName);
        ns.AddNamespace("ext", UblNs.Ext.NamespaceName);
        var content = document.SelectSingleNode("/inv:Invoice/ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent", ns) as XmlElement
            ?? throw new DomainException("SIGN_NO_EXTENSION", "UBL belgesinde imza için ext:ExtensionContent bulunamadı.");
        if (content.HasChildNodes)
        {
            throw new DomainException("SIGN_ALREADY_SIGNED", "Belge zaten imzalanmış.");
        }

        AppendSignature(document, content, signatureId, cert, key, clock.TurkeyNow);
        return document;
    }

    /// <summary>Belgenin tamamını kapsayan XAdES-BES imzasını verilen öğenin son çocuğu olarak ekler.</summary>
    internal static XmlElement AppendSignature(XmlDocument document, XmlElement parent, string signatureId, X509Certificate2 cert, RSA key, DateTimeOffset signingTime)
    {
        var signedPropertiesId = "SignedProperties_" + signatureId;
        var qualifying = BuildQualifyingProperties(document, signatureId, signedPropertiesId, cert, signingTime);
        var holder = document.CreateElement("holder");
        holder.AppendChild(qualifying);

        var signed = new XadesSignedXml(document) { SigningKey = key, Detached = qualifying };
        signed.Signature.Id = signatureId;
        signed.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
        signed.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;

        var documentReference = new Reference(string.Empty) { DigestMethod = SignedXml.XmlDsigSHA256Url };
        documentReference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        signed.AddReference(documentReference);

        var propertiesReference = new Reference("#" + signedPropertiesId) { Type = SignedPropertiesType, DigestMethod = SignedXml.XmlDsigSHA256Url };
        propertiesReference.AddTransform(new XmlDsigExcC14NTransform());
        signed.AddReference(propertiesReference);

        var keyInfo = new KeyInfo();
        var x509Data = new KeyInfoX509Data(cert);
        x509Data.AddSubjectName(cert.Subject);
        keyInfo.AddClause(x509Data);
        keyInfo.AddClause(new RSAKeyValue(key));
        signed.KeyInfo = keyInfo;

        signed.AddObject(new DataObject { Data = holder.ChildNodes });
        signed.ComputeSignature();

        return (XmlElement)parent.AppendChild(document.ImportNode(signed.GetXml(), deep: true))!;
    }

    /// <summary>
    /// İstemci tarafındaki USB Mali Mühür / E-İmza akıllı kartının yalnızca kanonikleştirilmiş ds:SignedInfo
    /// baytlarını RSA-SHA256 ile imzalaması için XAdES-BES şablonunu üretir. Özel anahtar sunucuya hiç gelmez.
    /// </summary>
    internal static (XmlDocument PreparedDocument, byte[] SignedInfoCanonicalBytes, byte[] SignedInfoHash) PrepareExternalSignature(
        XmlDocument document,
        string signatureId,
        X509Certificate2 publicCert,
        DateTimeOffset signingTime)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(publicCert);
        using var publicRsa = publicCert.GetRSAPublicKey()
            ?? throw new DomainException("SIGN_NO_PUBLIC_KEY", "Sertifikada RSA genel anahtarı bulunamadı.");

        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("inv", UblNs.Invoice.NamespaceName);
        ns.AddNamespace("ext", UblNs.Ext.NamespaceName);
        var content = document.SelectSingleNode("/inv:Invoice/ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent", ns) as XmlElement
            ?? throw new DomainException("SIGN_NO_EXTENSION", "UBL belgesinde imza için ext:ExtensionContent bulunamadı.");
        if (content.HasChildNodes)
        {
            throw new DomainException("SIGN_ALREADY_SIGNED", "Belge zaten imzalanmış.");
        }

        var signedPropertiesId = "SignedProperties_" + signatureId;
        var qualifying = BuildQualifyingProperties(document, signatureId, signedPropertiesId, publicCert, signingTime);
        var holder = document.CreateElement("holder");
        holder.AppendChild(qualifying);

        using var captureKey = new CaptureHashRsa(publicRsa);
        var signed = new XadesSignedXml(document) { SigningKey = captureKey, Detached = qualifying };
        signed.Signature.Id = signatureId;
        signed.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
        signed.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;

        var documentReference = new Reference(string.Empty) { DigestMethod = SignedXml.XmlDsigSHA256Url };
        documentReference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        signed.AddReference(documentReference);

        var propertiesReference = new Reference("#" + signedPropertiesId) { Type = SignedPropertiesType, DigestMethod = SignedXml.XmlDsigSHA256Url };
        propertiesReference.AddTransform(new XmlDsigExcC14NTransform());
        signed.AddReference(propertiesReference);

        var keyInfo = new KeyInfo();
        var x509Data = new KeyInfoX509Data(publicCert);
        x509Data.AddSubjectName(publicCert.Subject);
        keyInfo.AddClause(x509Data);
        keyInfo.AddClause(new RSAKeyValue(publicRsa));
        signed.KeyInfo = keyInfo;

        signed.AddObject(new DataObject { Data = holder.ChildNodes });
        signed.ComputeSignature();

        var rawSignedInfo = signed.SignedInfo.GetXml();
        var c14nDoc = new XmlDocument { PreserveWhitespace = true };
        c14nDoc.AppendChild(c14nDoc.ImportNode(rawSignedInfo, deep: true));
        var c14n = new XmlDsigC14NTransform();
        c14n.LoadInput(c14nDoc);
        using var c14nStream = (Stream)c14n.GetOutput(typeof(Stream));
        using var ms = new MemoryStream();
        c14nStream.CopyTo(ms);
        var canonicalBytes = ms.ToArray();
        var hash = captureKey.CapturedHash ?? SHA256.HashData(canonicalBytes);

        _ = content.AppendChild(document.ImportNode(signed.GetXml(), deep: true));
        return (document, canonicalBytes, hash);
    }

    internal static void ApplyExternalSignatureValue(XmlDocument preparedDocument, byte[] signatureValue)
    {
        ArgumentNullException.ThrowIfNull(preparedDocument);
        ArgumentNullException.ThrowIfNull(signatureValue);
        var sigValueNode = preparedDocument
            .GetElementsByTagName("SignatureValue", SignedXml.XmlDsigNamespaceUrl)
            .OfType<XmlElement>()
            .FirstOrDefault()
            ?? throw new DomainException("SIGN_BUILD_ERROR", "Hazırlanan belgede ds:SignatureValue öğesi bulunamadı.");
        sigValueNode.InnerText = Convert.ToBase64String(signatureValue);
    }

    private sealed class CaptureHashRsa(RSA publicRsa) : RSA
    {
        private readonly RSAParameters _pub = publicRsa.ExportParameters(includePrivateParameters: false);

        public byte[]? CapturedHash { get; private set; }

        public override int KeySize
        {
            get => publicRsa.KeySize;
            set => throw new NotSupportedException();
        }

        public override KeySizes[] LegalKeySizes => publicRsa.LegalKeySizes;

        public override RSAParameters ExportParameters(bool includePrivateParameters) =>
            includePrivateParameters ? throw new CryptographicException("Private key is on client smart card.") : _pub;

        public override void ImportParameters(RSAParameters parameters) => throw new NotSupportedException();

        public override byte[] SignHash(byte[] hash, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding)
        {
            CapturedHash = [.. hash];
            return new byte[Math.Max(128, _pub.Modulus?.Length ?? 256)];
        }
    }

    public SignatureVerification Verify(XmlDocument document, bool requireTrustedCertificate = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        var nodes = document.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);
        if (nodes.Count == 0)
        {
            return new SignatureVerification(false, false, null, "İmza yok.");
        }

        if (nodes.Count > 1)
        {
            return new SignatureVerification(true, false, null, "Birden fazla imza bulundu; imza sarmalama (wrapping) riskine karşı reddedildi.");
        }

        try
        {
            var signed = new XadesSignedXml(document);
            signed.LoadXml((XmlElement)nodes[0]!);

            if (!signed.SignedInfo!.References.OfType<Reference>().Any(r => r.Uri == string.Empty))
            {
                return new SignatureVerification(true, false, null, "İmza belgenin tamamını kapsamıyor (URI=\"\" referansı yok).");
            }

            var chainCertificates = signed.KeyInfo.OfType<KeyInfoX509Data>()
                .SelectMany(d => d.Certificates?.OfType<X509Certificate2>() ?? [])
                .ToArray();
            try
            {
                var cert = chainCertificates.FirstOrDefault();
                if (cert is null)
                {
                    return new SignatureVerification(true, false, null, "İmzada X509 sertifikası yok.");
                }

                var valid = signed.CheckSignature(cert, verifySignatureOnly: true);
                if (!valid)
                {
                    return new SignatureVerification(true, false, cert.Subject, "Belge imzasının bütünlüğü doğrulanamadı.");
                }

                var requireTrust = requireTrustedCertificate || !(environment.IsDevelopment() || environment.IsEnvironment("Demo"));
                if (!requireTrust)
                {
                    return new SignatureVerification(true, true, cert.Subject, null, IntegrityValid: true);
                }

                var trusted = IsTrusted(cert, chainCertificates);
                return new SignatureVerification(true, trusted, cert.Subject,
                    trusted ? null : "Sertifika zinciri, geçerlilik veya iptal durumu doğrulanamadı.",
                    IntegrityValid: true, CertificateTrusted: trusted);
            }
            finally
            {
                foreach (var c in chainCertificates)
                {
                    c.Dispose();
                }
            }
        }
        catch (CryptographicException ex)
        {
            return new SignatureVerification(true, false, null, "İmza işlenemedi: " + ex.Message);
        }
    }

    private bool IsTrusted(X509Certificate2 certificate, X509Certificate2[] intermediates)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.VerificationTime = clock.UtcNow.UtcDateTime;
        chain.ChainPolicy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ExtraStore.AddRange(intermediates.Skip(1).ToArray());
        if (!chain.Build(certificate) || chain.ChainElements.Count < 2
            || !options.TrustedRootSha256.Contains(chain.ChainElements[^1].Certificate.GetCertHashString(HashAlgorithmName.SHA256), StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        chain.ChainPolicy.RevocationMode = X509RevocationMode.Offline;
        return chain.Build(certificate)
            && options.TrustedRootSha256.Contains(chain.ChainElements[^1].Certificate.GetCertHashString(HashAlgorithmName.SHA256), StringComparer.OrdinalIgnoreCase);
    }

    private static XmlElement BuildQualifyingProperties(XmlDocument doc, string signatureId, string signedPropertiesId, X509Certificate2 cert, DateTimeOffset signingTime)
    {
        XmlElement X(string name) => doc.CreateElement("xades", name, XadesNs);
        XmlElement D(string name) => doc.CreateElement("ds", name, SignedXml.XmlDsigNamespaceUrl);

        var qp = X("QualifyingProperties");
        qp.SetAttribute("xmlns:xades", XadesNs);
        qp.SetAttribute("xmlns:ds", SignedXml.XmlDsigNamespaceUrl);
        qp.SetAttribute("Target", "#" + signatureId);

        var sp = X("SignedProperties");
        sp.SetAttribute("Id", signedPropertiesId);
        var ssp = X("SignedSignatureProperties");

        var time = X("SigningTime");
        time.InnerText = signingTime.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

        var digestMethod = D("DigestMethod");
        digestMethod.SetAttribute("Algorithm", SignedXml.XmlDsigSHA256Url);
        var digestValue = D("DigestValue");
        digestValue.InnerText = Convert.ToBase64String(SHA256.HashData(cert.RawData));
        var certDigest = X("CertDigest");
        certDigest.AppendChild(digestMethod);
        certDigest.AppendChild(digestValue);

        var issuerName = D("X509IssuerName");
        issuerName.InnerText = cert.Issuer;
        var serial = D("X509SerialNumber");
        serial.InnerText = BigInteger.Parse("0" + cert.SerialNumber, NumberStyles.HexNumber, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        var issuerSerial = X("IssuerSerial");
        issuerSerial.AppendChild(issuerName);
        issuerSerial.AppendChild(serial);

        var certElement = X("Cert");
        certElement.AppendChild(certDigest);
        certElement.AppendChild(issuerSerial);
        var signingCertificate = X("SigningCertificate");
        signingCertificate.AppendChild(certElement);

        ssp.AppendChild(time);
        ssp.AppendChild(signingCertificate);

        var claimedRole = X("ClaimedRole");
        claimedRole.InnerText = "Supplier";
        var claimedRoles = X("ClaimedRoles");
        claimedRoles.AppendChild(claimedRole);
        var signerRole = X("SignerRole");
        signerRole.AppendChild(claimedRoles);
        ssp.AppendChild(signerRole);
        sp.AppendChild(ssp);
        qp.AppendChild(sp);
        return qp;
    }

    private sealed class XadesSignedXml(XmlDocument document) : SignedXml(document)
    {
        public XmlElement? Detached { get; init; }

        public override XmlElement? GetIdElement(XmlDocument? document, string idValue)
        {
            var found = base.GetIdElement(document, idValue);
            if (found is not null || Detached is null)
            {
                return found;
            }

            return Detached.GetElementsByTagName("*").OfType<XmlElement>()
                .FirstOrDefault(e => e.GetAttribute("Id") == idValue);
        }
    }
}
