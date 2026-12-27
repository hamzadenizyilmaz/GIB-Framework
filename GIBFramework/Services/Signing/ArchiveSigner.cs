using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace GIBFramework.Services.Signing;

/// <summary>
/// e-Arşiv raporu için XAdES-A imzası (ETSI TS 101 903 v1.4.2): imza, imza zaman damgası, sertifika ve iptal referansları
/// ile değerleri, bunların zaman damgası ve son olarak arşiv zaman damgası.
/// </summary>
public sealed class ArchiveSigner(ISigningCertificateProvider certificates, ITimestampService timestamps, ICertificateEvidenceSource evidence, IClock clock)
{
    private const string Ds = SignedXml.XmlDsigNamespaceUrl;
    private const string Xades = "http://uri.etsi.org/01903/v1.3.2#";
    private const string Xades141 = "http://uri.etsi.org/01903/v1.4.1#";
    private const string C14N = SignedXml.XmlDsigC14NTransformUrl;

    /// <param name="parentName">İmzanın son çocuk olarak ekleneceği öğenin, kökün altındaki yerel adı.</param>
    /// <param name="precheck">İmzalı belgeyi zaman damgası istenmeden önce denetler; uygun değilse hata fırlatır.</param>
    public async Task<byte[]> SignAsync(XmlDocument document, string parentName, string signatureId, Action<byte[]> precheck, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(precheck);
        var certificate = certificates.GetSigningCertificate();
        using var key = certificate.GetRSAPrivateKey()
            ?? throw new DomainException("SIGN_NO_KEY", "İmza sertifikasının RSA özel anahtarına erişilemiyor.");
        // Sertifika sorunu, zaman damgası harcanmadan önce ortaya çıkar.
        var signerEvidence = await evidence.CollectAsync(certificate, [], ct);

        var parent = document.DocumentElement!.ChildNodes.OfType<XmlElement>().Single(e => e.LocalName == parentName);
        XadesSigner.AppendSignature(document, parent, signatureId, certificate, key, clock.TurkeyNow);
        // Özetler, saklanacak baytların yeniden okunmuş hâli üzerinden alınır; ad alanı bağlamı böylece kesindir.
        document = Reload(document);
        precheck(ToBytes(document));
        var covered = SignedReferences(document);

        var signatureTimestamp = await StampAsync(Canonical(Part(document, "SignatureValue")), ct);
        document = Append(document, Timestamp(document, "SignatureTimeStamp", Xades, signatureId + "_STS", signatureTimestamp));

        var authorities = signerEvidence.Chain.Skip(1).ToList();
        var lastTimestamp = signatureTimestamp;
        if (authorities.Count > 0 && signerEvidence.Lists.Count > 0)
        {
            document = Append(document, CertificateReferences(document, authorities));
            document = Append(document, RevocationReferences(document, signerEvidence.Lists));
            lastTimestamp = await StampAsync(
                [.. Canonical(Part(document, "SignatureValue")), .. Unsigned(document).SelectMany(Canonical)], ct);
            document = Append(document, Timestamp(document, "SigAndRefsTimeStamp", Xades, signatureId + "_RTS", lastTimestamp));
        }

        var tokenCertificates = lastTimestamp.AsSignedCms().Certificates;
        var stamper = lastTimestamp.AsSignedCms().SignerInfos[0].Certificate
            ?? throw new DomainException("EARSIV_TIMESTAMP_FAILED", "Zaman damgası, imzalayan sertifikayı içermiyor.");
        var stamperEvidence = await evidence.CollectAsync(stamper, tokenCertificates, ct);
        var validation = document.CreateElement("xades141", "TimeStampValidationData", Xades141);
        validation.AppendChild(CertificateValues(document, stamperEvidence.Chain));
        if (stamperEvidence.Lists.Count > 0) validation.AppendChild(RevocationValues(document, stamperEvidence.Lists));
        document = Append(document, validation);

        document = Append(document, CertificateValues(document, signerEvidence.Chain));
        if (signerEvidence.Lists.Count > 0) document = Append(document, RevocationValues(document, signerEvidence.Lists));

        var archive = await StampAsync(ArchiveInput(document, covered, Unsigned(document)), ct);
        document = Append(document, Timestamp(document, "ArchiveTimeStamp", Xades141, signatureId + "_ATS", archive));

        var bytes = ToBytes(document);
        var problems = Verify(bytes);
        return problems.Count == 0
            ? bytes
            : throw new ValidationFailedException("EARSIV_SIGNATURE_INVALID", "Oluşturulan rapor imzası kendi denetiminden geçmedi.", problems);
    }

    /// <summary>İmza bütünlüğünü ve her zaman damgasının kapsadığı veriyi yeniden hesaplayarak denetler.</summary>
    public static IReadOnlyList<string> Verify(byte[] report)
    {
        var problems = new List<string>();
        try
        {
            var document = Load(report);
            if (document.GetElementsByTagName("Signature", Ds).Count != 1) return ["Raporda tek bir imza olmalıdır."];
            var signed = new SignedXml(document);
            signed.LoadXml(SignatureOf(document));
            var signer = signed.KeyInfo.OfType<KeyInfoX509Data>().SelectMany(d => d.Certificates?.OfType<X509Certificate2>() ?? []).FirstOrDefault();
            if (signer is null || !signed.SignedInfo!.References.OfType<Reference>().Any(r => r.Uri == string.Empty) || !signed.CheckSignature(signer, verifySignatureOnly: true))
            {
                return ["Rapor imzasının bütünlüğü doğrulanamadı."];
            }

            var covered = SignedReferences(document);
            var before = new List<XmlElement>();
            var archived = false;
            foreach (var property in Unsigned(document))
            {
                var input = (property.LocalName, property.NamespaceURI) switch
                {
                    ("SignatureTimeStamp", Xades) => Canonical(Part(document, "SignatureValue")),
                    ("SigAndRefsTimeStamp", Xades) => [.. Canonical(Part(document, "SignatureValue")), .. before.SelectMany(Canonical)],
                    ("ArchiveTimeStamp", Xades141) => ArchiveInput(document, covered, before),
                    _ => null,
                };
                archived = property.LocalName == "ArchiveTimeStamp";
                if (input is not null)
                {
                    var encoded = property.GetElementsByTagName("EncapsulatedTimeStamp", Xades)[0]!.InnerText;
                    if (!Rfc3161TimestampToken.TryDecode(Convert.FromBase64String(encoded), out var token, out _)
                        || !token.VerifySignatureForData(input, out _, token.AsSignedCms().Certificates))
                    {
                        problems.Add($"{property.LocalName} zaman damgası kapsadığı veriyle uyuşmuyor.");
                    }
                }
                before.Add(property);
            }
            if (!archived) problems.Add("Arşiv zaman damgası yok.");
        }
        catch (Exception ex) when (ex is CryptographicException or XmlException or FormatException or InvalidOperationException or NullReferenceException)
        {
            problems.Add("Rapor imzası işlenemedi: " + ex.Message);
        }
        return problems;
    }

    private Task<Rfc3161TimestampToken> StampAsync(byte[] data, CancellationToken ct) => timestamps.StampAsync(SHA256.HashData(data), ct);

    /// <summary>SignedInfo'daki referansların özetlenen baytları; DigestValue ile uyuşmayan referans kabul edilmez.</summary>
    private static byte[] SignedReferences(XmlDocument document)
    {
        var output = new MemoryStream();
        foreach (var reference in Part(document, "SignedInfo").ChildNodes.OfType<XmlElement>().Where(e => e.LocalName == "Reference"))
        {
            var uri = reference.GetAttribute("URI");
            byte[] octets;
            if (uri.Length == 0)
            {
                var copy = Load(ToBytes(document));
                var signature = SignatureOf(copy);
                signature.ParentNode!.RemoveChild(signature);
                octets = Transform(new XmlDsigC14NTransform(), copy);
            }
            else
            {
                var target = document.GetElementsByTagName("SignedProperties", Xades).OfType<XmlElement>().Single(e => "#" + e.GetAttribute("Id") == uri);
                octets = Transform(new XmlDsigExcC14NTransform(), Isolate(target));
            }

            var digest = reference.ChildNodes.OfType<XmlElement>().Single(e => e.LocalName == "DigestValue").InnerText;
            if (!SHA256.HashData(octets).AsSpan().SequenceEqual(Convert.FromBase64String(digest)))
            {
                throw new CryptographicException("İmza referansının özeti belgeyle uyuşmuyor.");
            }
            output.Write(octets);
        }
        return output.ToArray();
    }

    /// <summary>TS 101 903 v1.4.2 §8.2.1: referanslar, SignedInfo, SignatureValue, KeyInfo ve önceki imzasız özellikler.</summary>
    private static byte[] ArchiveInput(XmlDocument document, byte[] covered, IEnumerable<XmlElement> before) =>
    [
        .. covered,
        .. Canonical(Part(document, "SignedInfo")),
        .. Canonical(Part(document, "SignatureValue")),
        .. Canonical(Part(document, "KeyInfo")),
        .. before.SelectMany(Canonical),
    ];

    private static XmlElement Timestamp(XmlDocument document, string name, string ns, string id, Rfc3161TimestampToken token)
    {
        var element = document.CreateElement(ns == Xades ? "xades" : "xades141", name, ns);
        element.SetAttribute("Id", id);
        var method = document.CreateElement("ds", "CanonicalizationMethod", Ds);
        method.SetAttribute("Algorithm", C14N);
        element.AppendChild(method);
        element.AppendChild(Text(document, "xades", "EncapsulatedTimeStamp", Xades, Convert.ToBase64String(token.AsSignedCms().Encode())));
        return element;
    }

    private static XmlElement CertificateValues(XmlDocument document, IEnumerable<X509Certificate2> chain)
    {
        var values = document.CreateElement("xades", "CertificateValues", Xades);
        foreach (var certificate in chain)
        {
            values.AppendChild(Text(document, "xades", "EncapsulatedX509Certificate", Xades, Convert.ToBase64String(certificate.RawData)));
        }
        return values;
    }

    private static XmlElement RevocationValues(XmlDocument document, IEnumerable<RevocationList> lists)
    {
        var values = document.CreateElement("xades", "RevocationValues", Xades);
        var container = (XmlElement)values.AppendChild(document.CreateElement("xades", "CRLValues", Xades))!;
        foreach (var list in lists)
        {
            container.AppendChild(Text(document, "xades", "EncapsulatedCRLValue", Xades, Convert.ToBase64String(list.Raw)));
        }
        return values;
    }

    private static XmlElement CertificateReferences(XmlDocument document, IEnumerable<X509Certificate2> authorities)
    {
        var root = document.CreateElement("xades", "CompleteCertificateRefs", Xades);
        var references = (XmlElement)root.AppendChild(document.CreateElement("xades", "CertRefs", Xades))!;
        foreach (var certificate in authorities)
        {
            var item = (XmlElement)references.AppendChild(document.CreateElement("xades", "Cert", Xades))!;
            item.AppendChild(Digest(document, "CertDigest", certificate.RawData));
            var issuer = (XmlElement)item.AppendChild(document.CreateElement("xades", "IssuerSerial", Xades))!;
            issuer.AppendChild(Text(document, "ds", "X509IssuerName", Ds, certificate.Issuer));
            issuer.AppendChild(Text(document, "ds", "X509SerialNumber", Ds,
                new BigInteger(certificate.SerialNumberBytes.Span, isUnsigned: true, isBigEndian: true).ToString(CultureInfo.InvariantCulture)));
        }
        return root;
    }

    private static XmlElement RevocationReferences(XmlDocument document, IEnumerable<RevocationList> lists)
    {
        var root = document.CreateElement("xades", "CompleteRevocationRefs", Xades);
        var references = (XmlElement)root.AppendChild(document.CreateElement("xades", "CRLRefs", Xades))!;
        foreach (var list in lists)
        {
            var item = (XmlElement)references.AppendChild(document.CreateElement("xades", "CRLRef", Xades))!;
            item.AppendChild(Digest(document, "DigestAlgAndValue", list.Raw));
            var id = (XmlElement)item.AppendChild(document.CreateElement("xades", "CRLIdentifier", Xades))!;
            id.AppendChild(Text(document, "xades", "Issuer", Xades, list.Issuer.Name));
            id.AppendChild(Text(document, "xades", "IssueTime", Xades, list.ThisUpdate.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
            if (list.Number is { } number) id.AppendChild(Text(document, "xades", "Number", Xades, number.ToString(CultureInfo.InvariantCulture)));
        }
        return root;
    }

    private static XmlElement Digest(XmlDocument document, string name, byte[] data)
    {
        var element = document.CreateElement("xades", name, Xades);
        var method = document.CreateElement("ds", "DigestMethod", Ds);
        method.SetAttribute("Algorithm", SignedXml.XmlDsigSHA256Url);
        element.AppendChild(method);
        element.AppendChild(Text(document, "ds", "DigestValue", Ds, Convert.ToBase64String(SHA256.HashData(data))));
        return element;
    }

    private static XmlElement Text(XmlDocument document, string prefix, string name, string ns, string value)
    {
        var element = document.CreateElement(prefix, name, ns);
        element.InnerText = value;
        return element;
    }

    private static XmlDocument Append(XmlDocument document, XmlElement property)
    {
        var qualifying = (XmlElement)document.GetElementsByTagName("QualifyingProperties", Xades)[0]!;
        var unsigned = qualifying.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.LocalName == "UnsignedProperties")
            ?? (XmlElement)qualifying.AppendChild(document.CreateElement("xades", "UnsignedProperties", Xades))!;
        var container = unsigned.ChildNodes.OfType<XmlElement>().FirstOrDefault()
            ?? (XmlElement)unsigned.AppendChild(document.CreateElement("xades", "UnsignedSignatureProperties", Xades))!;
        container.AppendChild(property);
        return Reload(document);
    }

    private static List<XmlElement> Unsigned(XmlDocument document) =>
        [.. document.GetElementsByTagName("UnsignedSignatureProperties", Xades).OfType<XmlElement>().SelectMany(e => e.ChildNodes.OfType<XmlElement>())];

    private static XmlElement SignatureOf(XmlDocument document) => (XmlElement)document.GetElementsByTagName("Signature", Ds)[0]!;

    private static XmlElement Part(XmlDocument document, string name) =>
        SignatureOf(document).ChildNodes.OfType<XmlElement>().Single(e => e.LocalName == name && e.NamespaceURI == Ds);

    /// <summary>Öğenin belge içindeki ad alanı bağlamıyla kapsayıcı C14N 1.0 çıktısı.</summary>
    private static byte[] Canonical(XmlElement element)
    {
        var isolated = Isolate(element);
        var root = isolated.DocumentElement!;
        foreach (var (prefix, ns) in element.CreateNavigator()!.GetNamespacesInScope(XmlNamespaceScope.ExcludeXml))
        {
            var name = prefix.Length == 0 ? "xmlns" : "xmlns:" + prefix;
            if (!root.HasAttribute(name)) root.SetAttribute(name, ns);
        }
        return Transform(new XmlDsigC14NTransform(), isolated);
    }

    private static XmlDocument Isolate(XmlElement element)
    {
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        document.LoadXml(element.OuterXml);
        return document;
    }

    private static byte[] Transform(Transform transform, XmlDocument input)
    {
        transform.LoadInput(input);
        using var output = (Stream)transform.GetOutput(typeof(Stream));
        var buffer = new MemoryStream();
        output.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static XmlDocument Reload(XmlDocument document) => Load(ToBytes(document));

    private static XmlDocument Load(byte[] bytes)
    {
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using var reader = XmlReader.Create(new MemoryStream(bytes, writable: false), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        document.Load(reader);
        return document;
    }

    private static byte[] ToBytes(XmlDocument document)
    {
        var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false), Indent = false, NewLineHandling = NewLineHandling.None }))
        {
            document.Save(writer);
        }
        return output.ToArray();
    }
}
