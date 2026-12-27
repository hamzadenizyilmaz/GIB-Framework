using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace GIBFramework.Infrastructure.Providers;

/// <summary>
/// e-Arşiv Teknik Kılavuzu v1.19, bölüm 12: SOAP iletisindeki Timestamp ve Body blokları mali mühür ya da NES ile,
/// DirectReference anahtar tanımlayıcısı, exc-c14n ve rsa-sha256 kullanılarak imzalanır.
/// </summary>
internal static class WsSecurity
{
    internal const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    internal const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private const string X509ValueType = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-x509-token-profile-1.0#X509v3";
    private const string Base64Encoding = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary";
    private const string Soap12 = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly TimeSpan Validity = TimeSpan.FromMinutes(5);

    public static string Sign(string soapXml, X509Certificate2 certificate, DateTimeOffset now)
    {
        var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        doc.LoadXml(soapXml);
        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("s", Soap12);
        var body = (XmlElement)doc.SelectSingleNode("/s:Envelope/s:Body", ns)!;
        var header = (XmlElement)doc.SelectSingleNode("/s:Envelope/s:Header", ns)!;

        var suffix = Guid.NewGuid().ToString("N");
        var bodyId = "Body-" + suffix;
        var timestampId = "TS-" + suffix;
        var tokenId = "X509-" + suffix;
        body.SetAttribute("Id", Wsu, bodyId);
        body.GetAttributeNode("Id", Wsu)!.Prefix = "wsu";

        var security = doc.CreateElement("wsse", "Security", Wsse);
        var mustUnderstand = doc.CreateAttribute(header.Prefix, "mustUnderstand", Soap12);
        mustUnderstand.Value = "true";
        security.Attributes.Append(mustUnderstand);
        header.AppendChild(security);

        var timestamp = doc.CreateElement("wsu", "Timestamp", Wsu);
        SetId(doc, timestamp, timestampId);
        AppendText(doc, timestamp, "Created", now.UtcDateTime);
        AppendText(doc, timestamp, "Expires", now.UtcDateTime + Validity);
        security.AppendChild(timestamp);

        var token = doc.CreateElement("wsse", "BinarySecurityToken", Wsse);
        token.SetAttribute("EncodingType", Base64Encoding);
        token.SetAttribute("ValueType", X509ValueType);
        SetId(doc, token, tokenId);
        token.InnerText = Convert.ToBase64String(certificate.RawData);
        security.AppendChild(token);

        using var key = certificate.GetRSAPrivateKey()
            ?? throw new DomainException("SIGN_NO_KEY", "SOAP iletisi için imza sertifikasının RSA özel anahtarına erişilemiyor.");
        var signed = new WsuSignedXml(doc) { SigningKey = key };
        signed.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        signed.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        foreach (var id in new[] { timestampId, bodyId })
        {
            var reference = new Reference("#" + id) { DigestMethod = SignedXml.XmlDsigSHA256Url };
            reference.AddTransform(new XmlDsigExcC14NTransform());
            signed.AddReference(reference);
        }

        var tokenReference = doc.CreateElement("wsse", "SecurityTokenReference", Wsse);
        var direct = doc.CreateElement("wsse", "Reference", Wsse);
        direct.SetAttribute("URI", "#" + tokenId);
        direct.SetAttribute("ValueType", X509ValueType);
        tokenReference.AppendChild(direct);
        signed.KeyInfo = new KeyInfo();
        signed.KeyInfo.AddClause(new KeyInfoNode(tokenReference));
        signed.ComputeSignature();
        security.AppendChild(doc.ImportNode(signed.GetXml(), deep: true));
        return doc.OuterXml;
    }

    /// <summary>İmzayı iletideki BinarySecurityToken ile doğrular ve kapsanan öğe kimliklerini döndürür.</summary>
    internal static (bool Valid, string[] SignedElements) Verify(string soapXml)
    {
        var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        doc.LoadXml(soapXml);
        var token = (XmlElement)doc.GetElementsByTagName("BinarySecurityToken", Wsse)[0]!;
        using var certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(token.InnerText));
        var signed = new WsuSignedXml(doc);
        signed.LoadXml((XmlElement)doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);
        var covered = signed.SignedInfo!.References.Cast<Reference>()
            .Select(r => signed.GetIdElement(doc, r.Uri!.TrimStart('#'))!.LocalName).ToArray();
        return (signed.CheckSignature(certificate, verifySignatureOnly: true), covered);
    }

    private static void SetId(XmlDocument doc, XmlElement element, string id)
    {
        var attribute = doc.CreateAttribute("wsu", "Id", Wsu);
        attribute.Value = id;
        element.Attributes.Append(attribute);
    }

    private static void AppendText(XmlDocument doc, XmlElement parent, string name, DateTime utc)
    {
        var element = doc.CreateElement("wsu", name, Wsu);
        element.InnerText = utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);
        parent.AppendChild(element);
    }

    private sealed class WsuSignedXml(XmlDocument document) : SignedXml(document)
    {
        public override XmlElement? GetIdElement(XmlDocument? document, string idValue)
        {
            // Aynı kimliğin iki öğede bulunması imza sarmalama belirtisidir; böyle bir ileti çözülmez.
            var matches = document!.GetElementsByTagName("*").OfType<XmlElement>()
                .Where(e => e.GetAttribute("Id", Wsu) == idValue).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
    }
}
