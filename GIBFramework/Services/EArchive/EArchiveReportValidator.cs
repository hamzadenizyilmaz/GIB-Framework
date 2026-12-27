using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Xsl;

namespace GIBFramework.Services.EArchive;

/// <summary>
/// e-Arşiv raporunu GİB'in yayımladığı eArsiv.xsd ve Schematron dosyasıyla doğrular. Paket kurulu değilse veya
/// dosyaların özeti kurulum manifestiyle uyuşmuyorsa rapor geçerli sayılmaz.
/// </summary>
public sealed class EArchiveReportValidator(IHostEnvironment host)
{
    private readonly Lazy<(XmlSchemaSet Schemas, XslCompiledTransform Rules)> _package = new(() => Load(Path.Combine(host.ContentRootPath, "DAL", "Gib")));

    public IReadOnlyList<string> Validate(byte[] report)
    {
        ArgumentNullException.ThrowIfNull(report);
        (XmlSchemaSet Schemas, XslCompiledTransform Rules) package;
        try
        {
            package = _package.Value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or KeyNotFoundException
            or XmlException or XmlSchemaException or XsltException)
        {
            throw new DomainException("EARSIV_PACKAGE_MISSING",
                $"GİB e-Arşiv şema paketi kurulu değil veya bozuk ({ex.Message}). Sunucuda tools\\Install-GibOfficialSchemas.ps1 betiğini çalıştırın.");
        }

        var problems = new List<string>();
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null, Schemas = package.Schemas };
        using (var reader = XmlReader.Create(new MemoryStream(report, writable: false), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
        {
            document.Load(reader);
        }
        document.Validate((_, e) =>
        {
            if (problems.Count >= 50) return;
            var node = (e.Exception as XmlSchemaValidationException)?.SourceObject as XmlNode;
            while (node is not null && node.LocalName is not ("fatura" or "faturaIptal" or "faturaItiraz")) node = node.ParentNode;
            var number = node?.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName is "faturaNo" or "belgeNo")?.InnerText;
            problems.Add((number is null ? "XSD: " : $"XSD ({number}): ") + e.Message);
        });

        using var output = new StringWriter();
        // Resmî dönüşüm düz ileti yazar ama çıktı türünü XML bırakır; bildirim satırı ihlal sayılmaz.
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { OmitXmlDeclaration = true, ConformanceLevel = ConformanceLevel.Fragment }))
        {
            package.Rules.Transform(document, null, writer);
        }
        problems.AddRange(System.Net.WebUtility.HtmlDecode(output.ToString()).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(50).Select(m => "Schematron: " + m));
        return problems;
    }

    private static (XmlSchemaSet, XslCompiledTransform) Load(string root)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
        var directory = Path.Combine(root, "earsiv");
        var files = manifest.RootElement.GetProperty("earsivFiles").EnumerateArray()
            .ToDictionary(f => f.GetProperty("name").GetString()!, f => f.GetProperty("sha256").GetString()!, StringComparer.Ordinal);

        byte[] Read(string name)
        {
            var bytes = File.ReadAllBytes(Path.Combine(directory, name));
            return files.TryGetValue(name, out var expected) && Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected, StringComparison.OrdinalIgnoreCase)
                ? bytes
                : throw new InvalidDataException($"{name} özeti manifestle uyuşmuyor");
        }

        var schemas = new XmlSchemaSet { XmlResolver = new PackageResolver(Read) };
        using (var reader = XmlReader.Create(new MemoryStream(Read("eArsiv.xsd")), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null },
            new Uri(PackageResolver.Base, "eArsiv.xsd").AbsoluteUri))
        {
            schemas.Add(null, reader);
        }
        schemas.Compile();

        var rules = new XslCompiledTransform();
        using (var reader = XmlReader.Create(new MemoryStream(Read("earsiv_schematron.net.xsl")), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
        {
            rules.Load(reader, XsltSettings.Default, null);
        }
        return (schemas, rules);
    }

    /// <summary>Şema içe aktarmalarını yalnız özeti doğrulanan paket dosyalarından karşılar; ağa ve başka dizine çıkmaz.</summary>
    private sealed class PackageResolver(Func<string, byte[]> read) : XmlResolver
    {
        public static readonly Uri Base = new("gibpaket://earsiv/");

        public override Uri ResolveUri(Uri? baseUri, string? relativeUri) => new(Base, relativeUri);

        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            ArgumentNullException.ThrowIfNull(absoluteUri);
            return absoluteUri.Scheme == Base.Scheme && absoluteUri.Host == Base.Host && absoluteUri.Segments.Length == 2
                ? new MemoryStream(read(absoluteUri.Segments[1]), writable: false)
                : throw new XmlException("e-Arşiv şema referansı resmî paketin dışında.");
        }
    }
}
