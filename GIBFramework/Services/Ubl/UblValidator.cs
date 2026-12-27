using System.Globalization;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Schema;
using System.Xml.XPath;
using System.Xml.Xsl;

namespace GIBFramework.Services.Ubl;

public sealed record UblIssue(string Code, FindingSeverity Severity, string Message);

public sealed partial class UblValidator(UblOptions options, IHostEnvironment environment)
{
    private static readonly string[] Profiles = ["TEMELFATURA", "TICARIFATURA", "EARSIVFATURA", "IHRACAT", "YOLCUBERABERFATURA", "KAMU"];
    private static readonly string[] TypeCodes = ["SATIS", "IADE", "TEVKIFAT", "ISTISNA", "OZELMATRAH", "IHRACKAYITLI"];
    private readonly Lazy<XmlSchemaSet?> _schemas = new(() => LoadSchemas(options, environment));
    private readonly Lazy<XslCompiledTransform?> _schematron = new(() => LoadSchematron(options, environment));

    /// <summary>Bulgu belgeden değil, sunucudaki eksik veya bozuk doğrulama paketinden kaynaklanıyor.</summary>
    public static bool IsEnvironmentProblem(string code) =>
        code is "UBL-XSD-NOT-CONFIGURED" or "UBL-XSD-LOAD-FAILED" or "UBL-SCHEMATRON-NOT-CONFIGURED" or "UBL-SCHEMATRON-LOAD-FAILED";

    public bool SchemaValidationAvailable => _schemas.Value is not null;
    public bool SchematronValidationAvailable => _schematron.Value is not null;
    public bool ProductionValidationAvailable => options.RequireSchemaValidation
        && !string.IsNullOrWhiteSpace(options.SchemaVersion) && IsSha256(options.SchemaSha256)
        && SchemaValidationAvailable && _schematron.Value is not null;

    public IReadOnlyList<UblIssue> Validate(XmlDocument document, bool requireSignature)
    {
        ArgumentNullException.ThrowIfNull(document);
        var issues = new List<UblIssue>();

        XmlSchemaSet? schemas;
        try
        {
            schemas = _schemas.Value;
        }
        catch (Exception ex) when (options.RequireSchemaValidation)
        {
            issues.Add(new UblIssue("UBL-XSD-LOAD-FAILED", FindingSeverity.Error, $"UBL-TR XSD paketi yüklenemedi veya bütünlük özeti doğrulamadı: {ex.Message}"));
            return issues;
        }

        if (schemas is not null)
        {
            var copy = new XmlDocument { PreserveWhitespace = true, XmlResolver = null, Schemas = schemas };
            copy.LoadXml(document.OuterXml);
            copy.Validate((_, e) => issues.Add(new UblIssue("UBL-XSD", e.Severity == XmlSeverityType.Error ? FindingSeverity.Error : FindingSeverity.Warning, e.Message)));
        }
        else
        {
            issues.Add(new UblIssue(
                "UBL-XSD-NOT-CONFIGURED",
                options.RequireSchemaValidation ? FindingSeverity.Error : FindingSeverity.Info,
                "UBL-TR XSD paketi yapılandırılmadı (Ubl:SchemaDirectory); XSD doğrulaması atlandı."));
        }

        UblInvoiceSummary s;
        try
        {
            s = UblInvoiceReader.Read(document);
        }
        catch (DomainException ex)
        {
            issues.Add(new UblIssue(ex.Code, FindingSeverity.Error, ex.Message));
            return issues;
        }

        Require(issues, s.UblVersionId == UblInvoiceWriter.UblVersionId, "UBL-VERSION", $"UBLVersionID {UblInvoiceWriter.UblVersionId} olmalıdır.");
        Require(issues, s.CustomizationId == UblInvoiceWriter.CustomizationId, "UBL-CUSTOMIZATION", $"CustomizationID {UblInvoiceWriter.CustomizationId} olmalıdır.");
        Require(issues, s.ProfileId is not null && Profiles.Contains(s.ProfileId), "UBL-PROFILE", $"Geçersiz ProfileID: '{s.ProfileId}'.");
        Require(issues, s.InvoiceTypeCode is not null && TypeCodes.Contains(s.InvoiceTypeCode), "UBL-TYPECODE", $"Geçersiz InvoiceTypeCode: '{s.InvoiceTypeCode}'.");
        Require(issues, s.Id is not null && DocumentNumberPattern().IsMatch(s.Id), "UBL-ID", $"Belge numarası 3 karakter + 4 hane yıl + 9 hane sıra biçiminde olmalıdır: '{s.Id}'.");
        Require(issues, Guid.TryParseExact(s.Uuid, "D", out var uuid) && uuid != Guid.Empty, "UBL-UUID", "UUID (ETTN) geçerli bir GUID olmalıdır.");
        Require(issues, DateOnly.TryParseExact(s.IssueDate, "yyyy-MM-dd", out _), "UBL-ISSUEDATE", "IssueDate yyyy-MM-dd biçiminde olmalıdır.");
        Require(issues, s.Currency is { Length: 3 }, "UBL-CURRENCY", "DocumentCurrencyCode 3 harfli ISO 4217 kodu olmalıdır.");
        Require(issues, s.LineCount > 0, "UBL-LINES", "En az bir InvoiceLine olmalıdır.");
        Require(issues, s.LineCountNumeric is null || s.LineCountNumeric == s.LineCount, "UBL-LINECOUNT", "LineCountNumeric satır sayısıyla uyuşmuyor.");

        CheckParty(issues, s.Supplier, "SUPPLIER", "Satıcı");
        CheckParty(issues, s.Customer, "CUSTOMER", "Alıcı");

        Require(issues, Close(s.LineExtensionAmount, s.SumOfLineExtensions), "UBL-TOTAL-LINES", "LineExtensionAmount satır toplamına eşit değil.");
        Require(issues, Close(s.TaxInclusiveAmount, (s.TaxExclusiveAmount ?? 0) + s.TaxTotal), "UBL-TOTAL-TAX", "TaxInclusiveAmount = TaxExclusiveAmount + vergiler olmalıdır.");
        Require(issues, Close(s.PayableAmount, (s.TaxInclusiveAmount ?? 0) - s.WithholdingTotal), "UBL-TOTAL-PAYABLE", "PayableAmount = TaxInclusiveAmount − tevkifat olmalıdır.");
        Require(issues, s.WithholdingTotal == 0 || s.InvoiceTypeCode is "TEVKIFAT" or "IADE", "UBL-WITHHOLDING-TYPE", "Tevkifat içeren fatura TEVKIFAT tipinde olmalıdır.");

        if (requireSignature)
        {
            Require(issues, s.HasSignature, "UBL-SIGNATURE", "Belge imzalı değil (ds:Signature yok).");
            if (s.HasSignature)
            {
                CheckSignatureStructure(document, issues);
            }
        }

        XslCompiledTransform? schematron;
        try
        {
            schematron = _schematron.Value;
        }
        catch (Exception ex) when (options.RequireSchemaValidation)
        {
            issues.Add(new UblIssue("UBL-SCHEMATRON-LOAD-FAILED", FindingSeverity.Error, $"GİB Schematron paketi yüklenemedi veya bütünlük özeti doğrulamadı: {ex.Message}"));
            return issues;
        }

        if (schematron is not null)
        {
            try
            {
                foreach (var finding in RunSchematron(schematron, document, SchematronType(s.ProfileId)))
                {
                    issues.Add(new UblIssue($"UBL-SCHEMATRON:{finding.RuleId}", FindingSeverity.Error, finding.Message));
                }
            }
            catch (Exception ex) when (ex is XsltException or XPathException or RegexMatchTimeoutException or ArgumentException or FormatException)
            {
                // Resmî kural değerlendirilemiyorsa belge geçerli sayılamaz.
                issues.Add(new UblIssue("UBL-SCHEMATRON-ERROR", FindingSeverity.Error, $"GİB Schematron kuralı bu belgede değerlendirilemedi: {(ex.InnerException ?? ex).Message}"));
            }
        }
        else if (options.RequireSchemaValidation)
        {
            issues.Add(new UblIssue("UBL-SCHEMATRON-NOT-CONFIGURED", FindingSeverity.Error, "GİB Schematron doğrulama paketi yapılandırılmadı (Ubl:SchematronPath); doğrulama atlanamaz."));
        }

        return issues;
    }

    /// <summary>Gönderim zarfını (SBDH) resmî Schematron kurallarıyla doğrular; kurallar yüklenemiyorsa zarf geçerli sayılmaz.</summary>
    public IReadOnlyList<UblIssue> ValidateEnvelope(byte[] envelopeXml)
    {
        try
        {
            using var stream = new MemoryStream(envelopeXml);
            var document = UblInvoiceReader.LoadSecure(stream);
            var profile = document.GetElementsByTagName("ProfileID", UblNs.Cbc.NamespaceName).Cast<XmlElement>().FirstOrDefault()?.InnerText;
            return RunSchematron(document, SchematronType(profile))
                .Select(f => new UblIssue($"UBL-SCHEMATRON:{f.RuleId}", FindingSeverity.Error, f.Message)).ToList();
        }
        catch (Exception ex) when (ex is XsltException or XPathException or RegexMatchTimeoutException or ArgumentException or FormatException
            or InvalidOperationException or IOException or UnauthorizedAccessException or XmlException or DomainException)
        {
            return [new UblIssue("UBL-SCHEMATRON-ERROR", FindingSeverity.Error, $"GİB zarf kuralları değerlendirilemedi: {(ex.InnerException ?? ex).Message}")];
        }
    }

    internal sealed record SchematronFinding(string RuleId, string Pattern, string Test, string Location, string Message);

    internal IReadOnlyList<SchematronFinding> RunSchematron(XmlDocument document, string type) =>
        RunSchematron(_schematron.Value ?? throw new InvalidOperationException("Schematron paketi yapılandırılmadı."), document, type);

    internal static string SchematronType(string? profileId) =>
        string.Equals(profileId, "EARSIVFATURA", StringComparison.Ordinal) ? "earchive" : "efatura";

    private static List<SchematronFinding> RunSchematron(XslCompiledTransform schematron, XmlDocument document, string type)
    {
        var args = new XsltArgumentList();
        args.AddParam("type", "", type);
        args.AddExtensionObject("urn:gibframework:xpath", new SchematronXPathExtensions());

        using var report = new MemoryStream();
        schematron.Transform(document, args, report);
        report.Position = 0;
        var result = UblInvoiceReader.LoadSecure(report);
        const string svrl = "http://purl.oclc.org/dsdl/svrl";
        if (result.DocumentElement is not { LocalName: "schematron-output", NamespaceURI: svrl })
        {
            throw new XsltException("Şematron çıktısı SVRL biçiminde değil.");
        }
        return result.GetElementsByTagName("failed-assert", svrl).Cast<XmlElement>()
            .Select(a => new SchematronFinding(a.GetAttribute("id"), a.GetAttribute("pattern"), a.GetAttribute("test"), a.GetAttribute("location"), a.InnerText.Trim()))
            .ToList();
    }

    /// <summary>
    /// Resmî GİB UBL-TR Schematron kurallarının kullandığı XPath 2.0 işlevlerini XSLT 1.0 motoruna sağlar.
    /// Değerlendirilemeyen girdi (geçersiz tarih, bozuk desen, birden çok düğüm) XPath 2.0'daki gibi hatadır;
    /// "geçti" veya "kaldı" olarak yorumlanmaz.
    /// </summary>
    public sealed partial class SchematronXPathExtensions
    {
        private const int TurkeyOffsetMinutes = 180;
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex> Patterns = new(StringComparer.Ordinal);

        public bool matches(object? input, string pattern) =>
            Patterns.GetOrAdd(pattern, static p => new Regex(ToDotNetPattern(p), RegexOptions.CultureInvariant, RegexTimeout))
                .IsMatch(SingleString(input) ?? string.Empty);

        public bool exists(XPathNodeIterator nodes) => nodes.Count > 0;

        public bool isDate(object? input) => TryParseDate(SingleString(input), out _);

        public bool isTime(object? input) =>
            SingleString(input) is { } text && TimePattern().IsMatch(text.Trim(XmlWhitespace));

        /// <summary>xs:date karşılaştırma değeri (UTC'ye indirgenmiş dakika). Boş dizi NaN verir; NaN ile karşılaştırma daima yanlıştır.</summary>
        public double dateNum(object? input)
        {
            if (SingleString(input) is not { } text) return double.NaN;
            return TryParseDate(text, out var minutes) ? minutes : throw new FormatException($"'{text}' geçerli bir xs:date değeri değil.");
        }

        public double currentDateNum()
        {
            var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(TurkeyOffsetMinutes)).DateTime);
            return (today.DayNumber * 1440d) - TurkeyOffsetMinutes;
        }

        public string path(XPathNodeIterator context)
        {
            if (!context.MoveNext()) return string.Empty;
            var segments = new Stack<string>();
            var node = context.Current!.Clone();
            while (node.NodeType != XPathNodeType.Root)
            {
                if (node.NodeType == XPathNodeType.Attribute)
                {
                    segments.Push("@" + (node.NamespaceURI.Length == 0 ? node.LocalName : $"Q{{{node.NamespaceURI}}}{node.LocalName}"));
                }
                else
                {
                    var index = 1;
                    var sibling = node.Clone();
                    while (sibling.MoveToPrevious())
                    {
                        if (sibling.NodeType == node.NodeType && sibling.LocalName == node.LocalName && sibling.NamespaceURI == node.NamespaceURI) index++;
                    }
                    segments.Push($"Q{{{node.NamespaceURI}}}{node.LocalName}[{index}]");
                }
                node.MoveToParent();
            }
            return "/" + string.Join('/', segments);
        }

        private static readonly char[] XmlWhitespace = [' ', '\t', '\r', '\n'];

        private static bool TryParseDate(string? text, out double utcMinutes)
        {
            utcMinutes = 0;
            var match = DatePattern().Match(text?.Trim(XmlWhitespace) ?? string.Empty);
            if (!match.Success || !DateOnly.TryParseExact(match.Groups["d"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                return false;
            }
            var zone = match.Groups["z"].Value;
            var offset = zone.Length == 0 ? TurkeyOffsetMinutes
                : zone == "Z" ? 0
                : (zone[0] == '-' ? -1 : 1) * ((int.Parse(zone.AsSpan(1, 2), CultureInfo.InvariantCulture) * 60) + int.Parse(zone.AsSpan(4, 2), CultureInfo.InvariantCulture));
            utcMinutes = (date.DayNumber * 1440d) - offset;
            return true;
        }

        /// <summary>XPath 2.0 ile .NET arasındaki iki fark: '$' yalnız metin sonudur, '\s' yalnız XML boşluklarıdır.</summary>
        private static string ToDotNetPattern(string pattern)
        {
            var result = new System.Text.StringBuilder(pattern.Length + 16);
            var inClass = false;
            for (var i = 0; i < pattern.Length; i++)
            {
                var c = pattern[i];
                if (c == '\\' && i + 1 < pattern.Length)
                {
                    var next = pattern[++i];
                    result.Append(next == 's' ? (inClass ? @" \t\r\n" : @"[ \t\r\n]") : $"\\{next}");
                    continue;
                }
                if (c == '[') inClass = true;
                else if (c == ']') inClass = false;
                result.Append(c == '$' && !inClass ? @"\z" : c.ToString());
            }
            return result.ToString();
        }

        private static string? SingleString(object? input)
        {
            switch (input)
            {
                case null: return null;
                case string s: return s;
                case XPathNavigator nav: return nav.Value;
                case XPathNodeIterator it:
                    if (!it.MoveNext()) return null;
                    var value = it.Current!.Value;
                    return it.MoveNext() ? throw new FormatException("Kural tek değer beklerken birden çok düğüm buldu.") : value;
                default: return Convert.ToString(input, CultureInfo.InvariantCulture);
            }
        }

        [GeneratedRegex(@"^(?<d>[0-9]{4}-[0-9]{2}-[0-9]{2})(?<z>Z|[+-](?:0[0-9]|1[0-3]):[0-5][0-9]|[+-]14:00)?\z")]
        private static partial Regex DatePattern();

        [GeneratedRegex(@"^(?:(?:[01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9](?:\.[0-9]+)?|24:00:00(?:\.0+)?)(?:Z|[+-](?:0[0-9]|1[0-3]):[0-5][0-9]|[+-]14:00)?\z")]
        private static partial Regex TimePattern();
    }

    private static void CheckSignatureStructure(XmlDocument document, List<UblIssue> issues)
    {
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("inv", UblNs.Invoice.NamespaceName);
        ns.AddNamespace("ext", UblNs.Ext.NamespaceName);
        ns.AddNamespace("cac", UblNs.Cac.NamespaceName);
        ns.AddNamespace("cbc", UblNs.Cbc.NamespaceName);
        ns.AddNamespace("ds", UblNs.Ds.NamespaceName);
        ns.AddNamespace("xades", UblNs.Xades.NamespaceName);

        var signatures = document.SelectNodes("/inv:Invoice/ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent/ds:Signature", ns)!;
        Require(issues, signatures.Count == 1, "GIB-SIG-PLACEMENT", "XAdES imzası ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent içinde tek ds:Signature olmalıdır.");
        if (signatures.Count != 1)
        {
            return;
        }

        var sig = signatures[0]!;
        Require(issues, sig.SelectNodes("ds:SignedInfo/ds:Reference[@URI='']", ns)!.Count == 1, "GIB-SIG-REFERENCE", "SignedInfo içinde tam olarak bir Reference URI=\"\" olmalıdır (enveloped).");
        Require(issues, sig.SelectNodes("ds:SignedInfo/ds:Reference/ds:Transforms", ns)!.Count > 0, "GIB-SIG-TRANSFORMS", "Reference Transforms elemanı zorunludur.");
        var method = sig.SelectSingleNode("ds:SignedInfo/ds:SignatureMethod/@Algorithm", ns)?.Value;
        Require(issues, method is not null && method != "http://www.w3.org/2000/09/xmldsig#rsa-sha1", "GIB-SIG-METHOD", "UBL 2.1 belgelerinde rsa-sha1 imza algoritması kullanılamaz.");
        Require(issues, sig.SelectSingleNode("ds:KeyInfo/ds:X509Data/ds:X509Certificate", ns) is not null, "GIB-SIG-CERT", "KeyInfo/X509Data/X509Certificate zorunludur.");
        Require(issues, sig.SelectSingleNode("ds:Object/xades:QualifyingProperties/xades:SignedProperties/xades:SignedSignatureProperties/xades:SigningTime", ns) is not null, "GIB-SIG-SIGNINGTIME", "XAdES SigningTime zorunludur.");
        Require(issues, sig.SelectSingleNode("ds:Object/xades:QualifyingProperties/xades:SignedProperties/xades:SignedSignatureProperties/xades:SigningCertificate", ns) is not null, "GIB-SIG-SIGNINGCERT", "XAdES SigningCertificate zorunludur.");
        Require(issues, document.SelectSingleNode("/inv:Invoice/cac:Signature/cbc:ID[@schemeID='VKN_TCKN']", ns) is not null, "GIB-SIG-CAC", "cac:Signature/cbc:ID@schemeID='VKN_TCKN' zorunludur.");
    }

    private static void CheckParty(List<UblIssue> issues, UblPartySummary p, string code, string label)
    {
        if (p.TaxId is null || !TaxIdentifier.TryParse(p.TaxId, out var id, out _))
        {
            issues.Add(new UblIssue($"UBL-{code}-ID", FindingSeverity.Error, $"{label} VKN/TCKN geçersiz veya eksik."));
            return;
        }

        Require(issues, p.Scheme == (id.Type == TaxIdentifierType.Vkn ? "VKN" : "TCKN"), $"UBL-{code}-SCHEME", $"{label} schemeID kimlik türüyle uyuşmuyor.");
        if (id.Type == TaxIdentifierType.Tckn)
        {
            Require(issues, !string.IsNullOrWhiteSpace(p.FirstName) && !string.IsNullOrWhiteSpace(p.FamilyName), $"UBL-{code}-PERSON", $"{label} TCKN'li gerçek kişi; Person/FirstName ve FamilyName zorunludur.");
        }
        else
        {
            Require(issues, !string.IsNullOrWhiteSpace(p.Name), $"UBL-{code}-NAME", $"{label} VKN'li; PartyName/Name zorunludur.");
        }
    }

    private static void Require(List<UblIssue> issues, bool condition, string code, string message)
    {
        if (!condition)
        {
            issues.Add(new UblIssue(code, FindingSeverity.Error, message));
        }
    }

    private static bool Close(decimal? actual, decimal expected) => actual is { } a && Math.Abs(a - expected) <= 0.01m;

    private static XmlSchemaSet? LoadSchemas(UblOptions options, IHostEnvironment environment)
    {
        if (string.IsNullOrWhiteSpace(options.SchemaDirectory))
        {
            return null;
        }

        var dir = Path.GetFullPath(options.SchemaDirectory, environment.ContentRootPath);
        var main = Directory.Exists(dir) ? Directory.GetFiles(dir, "UBL-Invoice-2.1.xsd", SearchOption.AllDirectories).FirstOrDefault() : null;
        if (main is null)
        {
            return null;
        }

        var schemaHashConfigured = !string.IsNullOrWhiteSpace(options.SchemaSha256);
        if (schemaHashConfigured)
        {
            var files = Directory.GetFiles(dir, "*.xsd", SearchOption.AllDirectories)
                .OrderBy(path => Path.GetRelativePath(dir, path).Replace('\\', '/'), StringComparer.Ordinal);
            var manifest = string.Join("\n", files.Select(path =>
                Path.GetRelativePath(dir, path).Replace('\\', '/') + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))));
            CheckHash(System.Text.Encoding.UTF8.GetBytes(manifest), options.SchemaSha256);
        }

        var set = new XmlSchemaSet { XmlResolver = new LocalSchemaResolver(dir) };
        if (schemaHashConfigured
            && Directory.EnumerateFiles(dir, "UBL-xmldsig-core-schema-2.1.xsd", SearchOption.AllDirectories).SingleOrDefault() is { } signatureSchema)
        {

            using var signatureReader = XmlReader.Create(signatureSchema, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Parse,
                XmlResolver = null,
                MaxCharactersFromEntities = 4096,
            });
            set.Add(null, signatureReader);
        }

        using var reader = XmlReader.Create(main, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        set.Add(null, reader);
        set.Compile();
        return set;
    }

    private static XslCompiledTransform? LoadSchematron(UblOptions options, IHostEnvironment environment)
    {
        if (string.IsNullOrWhiteSpace(options.SchematronPath))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(Path.GetFullPath(options.SchematronPath, environment.ContentRootPath));
        CheckHash(bytes, options.SchematronSha256);
        using var schemaStream = new MemoryStream(bytes);
        using var reader = XmlReader.Create(schemaStream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var stylesheet = new XslCompiledTransform();
        stylesheet.Load(reader, XsltSettings.Default, null);
        return stylesheet;
    }

    private static bool IsSha256(string hash) => hash.Length == 64 && hash.All(Uri.IsHexDigit);

    private static void CheckHash(byte[] bytes, string expected)
    {
        if (!IsSha256(expected) || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("UBL doğrulama paketinin SHA-256 özeti yapılandırmayla uyuşmuyor.");
        }
    }

    private sealed class LocalSchemaResolver(string directory) : XmlUrlResolver
    {
        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            var relative = absoluteUri.IsFile && !absoluteUri.IsUnc
                ? Path.GetRelativePath(directory, absoluteUri.LocalPath) : "..";
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || !relative.EndsWith(".xsd", StringComparison.OrdinalIgnoreCase))
            {
                throw new XmlException("UBL şema referansı yapılandırılmış XSD dizininin dışında.");
            }

            return File.OpenRead(absoluteUri.LocalPath);
        }
    }

    [GeneratedRegex("^[A-Z0-9]{3}[0-9]{4}[0-9]{9}$")]
    private static partial Regex DocumentNumberPattern();
}
