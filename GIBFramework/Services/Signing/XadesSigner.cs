using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;
using GIBFramework.Services.Ubl;

namespace GIBFramework.Services.Signing;

public sealed class XadesSigner(ISigningCertificateProvider certificates, IClock clock, IHostEnvironment environment,
    CertificateValidationService? validation = null) : IXmlSigner
{
    private const string XadesNs = "http://uri.etsi.org/01903/v1.3.2#";
    private const string SignedPropertiesType = "http://uri.etsi.org/01903#SignedProperties";

    public void EnsureCertificateBelongsTo(string supplierTaxId)
    {
        if (certificates.Mode == SigningMode.DevSelfSigned) return;
        var owner = OwnerTaxId(certificates.GetSigningCertificate());
        if (owner == supplierTaxId) return;
        throw new ForbiddenOperationException(
            "SIGN_CERT_TAXID_MISMATCH",
            owner is null
                ? "İmza sertifikasında VKN/TCKN bulunmuyor; belge imzalanmadı. Firmanın kendi mali mühür veya e-imza sertifikasını yapılandırın."
                : "İmza sertifikası bu firmaya ait değil; belge imzalanmadı. Firmanın kendi mali mühür veya e-imza sertifikasını yapılandırın.");
    }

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
        using var credential = certificates.GetSigningCredential();
        AppendSignature(document, SignatureParent(document), signatureId, credential.Certificate, credential.Key, clock.TurkeyNow);
        return document;
    }

    private static XmlElement SignatureParent(XmlDocument document)
    {
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("inv", UblNs.Invoice.NamespaceName);
        ns.AddNamespace("ext", UblNs.Ext.NamespaceName);
        var content = document.SelectSingleNode("/inv:Invoice/ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent", ns) as XmlElement
            ?? throw new DomainException("SIGN_NO_EXTENSION", "UBL belgesinde imza için ext:ExtensionContent bulunamadı.");
        return content.HasChildNodes ? throw new DomainException("SIGN_ALREADY_SIGNED", "Belge zaten imzalanmış.") : content;
    }

    internal static XmlElement AppendSignature(XmlDocument document, XmlElement parent, string signatureId, X509Certificate2 cert, AsymmetricAlgorithm key, DateTimeOffset signingTime)
    {
        var signedPropertiesId = "SignedProperties_" + signatureId;
        var qualifying = BuildQualifyingProperties(document, signatureId, signedPropertiesId, cert, signingTime);
        var holder = document.CreateElement("holder");
        holder.AppendChild(qualifying);

        var signed = new XadesSignedXml(document) { SigningKey = key, Detached = qualifying };
        signed.Signature.Id = signatureId;
        signed.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
        signed.SignedInfo.SignatureMethod = SigningAlgorithms.SignatureMethod(key);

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
        using var publicKey = SigningAlgorithms.PublicKey(cert);
        if (publicKey is RSA rsa) keyInfo.AddClause(new RSAKeyValue(rsa));
        signed.KeyInfo = keyInfo;
        signed.AddObject(new DataObject { Data = holder.ChildNodes });
        signed.ComputeSignature();
        return (XmlElement)parent.AppendChild(document.ImportNode(signed.GetXml(), deep: true))!;
    }

    internal static (XmlDocument PreparedDocument, byte[] SignedInfoCanonicalBytes, byte[] SignedInfoHash) PrepareExternalSignature(
        XmlDocument document,
        string signatureId,
        X509Certificate2 publicCert,
        DateTimeOffset signingTime)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(publicCert);
        using var publicKey = SigningAlgorithms.PublicKey(publicCert);
        byte[]? captured = null;
        using AsymmetricAlgorithm capture = publicKey is RSA rsa ? new CaptureHashRsa(rsa, hash => captured = hash) : new CaptureHashEcdsa((ECDsa)publicKey, hash => captured = hash);
        var signature = AppendSignature(document, SignatureParent(document), signatureId, publicCert, capture, signingTime);
        var signedInfo = signature.ChildNodes.OfType<XmlElement>().Single(e => e.LocalName == "SignedInfo");
        var canonicalBytes = ArchiveSigner.Canonical(signedInfo);
        var hash = CryptographicOperations.HashData(SigningAlgorithms.Hash(publicKey), canonicalBytes);
        if (!hash.AsSpan().SequenceEqual(captured))
        {
            throw new DomainException("SIGN_BUILD_ERROR", "İmzalanacak veri belgeyle eşleşmiyor; imza istenmedi.");
        }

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
        using var certificate = EmbeddedCertificate(preparedDocument)
            ?? throw new DomainException("SIGN_BUILD_ERROR", "Hazırlanan belgede imza sertifikası bulunamadı.");
        sigValueNode.InnerText = Convert.ToBase64String(SigningAlgorithms.ToXmlSignature(certificate, signatureValue));
    }

    internal static X509Certificate2? EmbeddedCertificate(XmlDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var nodes = document.GetElementsByTagName("X509Certificate", SignedXml.XmlDsigNamespaceUrl);
        return nodes.Count == 0 ? null : X509CertificateLoader.LoadCertificate(Convert.FromBase64String(nodes[0]!.InnerText));
    }

    private sealed class CaptureHashRsa(RSA publicKey, Action<byte[]> capture) : RSA
    {
        public override int KeySize { get => publicKey.KeySize; set => throw new NotSupportedException(); }

        public override RSAParameters ExportParameters(bool includePrivateParameters) =>
            includePrivateParameters ? throw new CryptographicException("Özel anahtar kullanıcının kartındadır.") : publicKey.ExportParameters(false);

        public override void ImportParameters(RSAParameters parameters) => throw new NotSupportedException();

        public override byte[] SignHash(byte[] hash, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding)
        {
            capture([.. hash]);
            return new byte[KeySize / 8];
        }
    }

    private sealed class CaptureHashEcdsa(ECDsa publicKey, Action<byte[]> capture) : ECDsa
    {
        public override int KeySize { get => publicKey.KeySize; set => throw new NotSupportedException(); }

        public override byte[] SignHash(byte[] hash)
        {
            capture([.. hash]);
            return new byte[(KeySize + 7) / 8 * 2];
        }

        public override bool VerifyHash(byte[] hash, byte[] signature) => publicKey.VerifyHash(hash, signature);
    }

    public async Task<SignatureVerification> VerifyAsync(XmlDocument document, CancellationToken ct, bool requireTrustedCertificate = false)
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

                using var publicKey = SigningAlgorithms.PublicKey(cert);
                var valid = signed.CheckSignature(publicKey);
                if (!valid)
                {
                    return new SignatureVerification(true, false, cert.Subject, "Belge imzasının bütünlüğü doğrulanamadı.");
                }

                var requireTrust = requireTrustedCertificate || !(environment.IsDevelopment() || environment.IsEnvironment("Demo"));
                if (!requireTrust)
                {
                    return new SignatureVerification(true, true, cert.Subject, null, IntegrityValid: true);
                }

                var problem = await TrustProblemAsync(cert, chainCertificates, ct);
                return new SignatureVerification(true, problem is null, cert.Subject, problem, IntegrityValid: true, CertificateTrusted: problem is null);
            }
            finally
            {
                foreach (var c in chainCertificates)
                {
                    c.Dispose();
                }
            }
        }
        catch (Exception ex) when (ex is CryptographicException or DomainException)
        {
            return new SignatureVerification(true, false, null, "İmza işlenemedi: " + ex.Message);
        }
    }

    private async Task<string?> TrustProblemAsync(X509Certificate2 certificate, X509Certificate2[] embedded, CancellationToken ct)
    {
        if (validation is null) return "Sertifika zinciri doğrulanamadı.";
        var report = await validation.ValidateAsync(certificate, null, ct, [.. embedded.Skip(1)]);
        return report.Usable ? null : string.Join(" ", report.Problems);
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
