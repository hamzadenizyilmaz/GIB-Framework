using System.Globalization;
using System.Text;

namespace GIBFramework.Services.Documents.Pdf;

// Each PDF embeds only the outlines it uses. Each Type 3 font uses one-byte
// codes, with no more than 100 entries in its ToUnicode bfchar section.
internal sealed class PdfFallback
{
    private const int GroupSize = 100;
    private const string Resource = "Gib.Pdf.Fallback";
    private readonly Dictionary<Rune, int> _codes = [];
    private static readonly Lazy<Dictionary<int, (ushort Width, long Offset, int Length)>> Index = new(ReadIndex);

    private static Stream Open() => typeof(PdfFallback).Assembly.GetManifestResourceStream(Resource)
        ?? throw new InvalidOperationException("PDF yazı tipi kaynağı bulunamadı.");

    private static Dictionary<int, (ushort, long, int)> ReadIndex()
    {
        using var stream = Open();
        using var reader = new BinaryReader(stream);
        var index = new Dictionary<int, (ushort, long, int)>();
        while (stream.Position < stream.Length)
        {
            var code = reader.ReadInt32();
            var width = reader.ReadUInt16();
            var length = reader.ReadInt32();
            index.Add(code, (width, stream.Position, length));
            stream.Seek(length, SeekOrigin.Current);
        }
        return index;
    }

    internal static int Width(Rune rune) => Index.Value.TryGetValue(rune.Value, out var entry)
        ? entry.Width
        : throw new ValidationFailedException("PDF_GLYPH",
            $"PDF yazı tipinde U+{rune.Value:X4} karakteri bulunmuyor. HTML veya XML çıktısını kullanın.", []);

    internal void Append(StringBuilder content, Rune rune, string size)
    {
        if (!_codes.TryGetValue(rune, out int code))
        {
            _ = Width(rune);
            code = _codes.Count;
            _codes.Add(rune, code);
        }
        content.Append(CultureInfo.InvariantCulture, $" /U{code / GroupSize} {size} Tf <{code % GroupSize + 1:X2}> Tj");
    }

    internal string Embed(Func<int> reserve, Action<int, string> set, Action<int, string, byte[]> setStream)
    {
        if (_codes.Count == 0) return string.Empty;
        using var source = Open();
        var resources = new StringBuilder();
        int group = 0;
        foreach (var runes in _codes.OrderBy(pair => pair.Value).Select(pair => pair.Key).Chunk(GroupSize))
        {
            var names = new StringBuilder();
            var widths = new StringBuilder();
            var procedures = new StringBuilder();
            var map = new StringBuilder("""
                /CIDInit /ProcSet findresource begin
                12 dict begin begincmap
                /CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def
                /CMapName /GibUnicode def /CMapType 2 def
                1 begincodespacerange <00> <FF> endcodespacerange

                """);
            map.AppendLine(CultureInfo.InvariantCulture, $"{runes.Length} beginbfchar");
            for (int i = 0; i < runes.Length; ++i)
            {
                var rune = runes[i];
                var entry = Index.Value[rune.Value];
                source.Position = entry.Offset;
                var data = new byte[entry.Length];
                source.ReadExactly(data);
                int id = reserve();
                setStream(id, "/Filter /FlateDecode", data);
                names.Append(CultureInfo.InvariantCulture, $" /g{i}");
                widths.Append(CultureInfo.InvariantCulture, $" {entry.Width}");
                procedures.Append(CultureInfo.InvariantCulture, $" /g{i} {id} 0 R");
                string hex = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(rune.ToString()));
                map.AppendLine(CultureInfo.InvariantCulture, $"<{i + 1:X2}> <{hex}>");
            }
            map.AppendLine("endbfchar endcmap CMapName currentdict /CMap defineresource pop end end");
            int unicode = reserve();
            setStream(unicode, "", Encoding.ASCII.GetBytes(map.ToString()));
            int font = reserve();
            set(font, FormattableString.Invariant($"<< /Type /Font /Subtype /Type3 /FontBBox [-1100 -1200 2400 1800] /FontMatrix [0.001 0 0 0.001 0 0] /FirstChar 1 /LastChar {runes.Length} /Widths [{widths}] /Resources << >> /CharProcs <<{procedures} >> /Encoding << /Type /Encoding /Differences [1{names}] >> /ToUnicode {unicode} 0 R >>"));
            resources.Append(CultureInfo.InvariantCulture, $" /U{group++} {font} 0 R");
        }
        return resources.ToString();
    }
}
