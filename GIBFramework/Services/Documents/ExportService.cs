using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using GIBFramework.Services.Documents.Pdf;

namespace GIBFramework.Services.Documents;

public static class ExportService
{
    public const int RowLimit = 10_000;
    public static void RequireSize(int count)
    {
        if (count > RowLimit)
            throw new ValidationFailedException("EXPORT_LIMIT", $"Dışa aktarım {RowLimit} satırla sınırlı. Filtreyi daraltın.", []);
    }

    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static byte[] BuildXlsx(
        string sheetName,
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);

        var safeName = SanitizeSheetName(sheetName);
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                </Types>
                """);

            WriteEntry(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);

            WriteEntry(zip, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                </Relationships>
                """);

            WriteEntry(zip, "xl/workbook.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets>
                    <sheet name="{EscapeXml(safeName)}" sheetId="1" r:id="rId1"/>
                  </sheets>
                </workbook>
                """);

            WriteEntry(zip, "xl/styles.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <numFmts count="1">
                    <numFmt numFmtId="164" formatCode="#,##0.00"/>
                  </numFmts>
                  <fonts count="2">
                    <font><sz val="11"/><name val="Calibri"/></font>
                    <font><b/><color rgb="FFFFFFFF"/><sz val="11"/><name val="Calibri"/></font>
                  </fonts>
                  <fills count="3">
                    <fill><patternFill patternType="none"/></fill>
                    <fill><patternFill patternType="gray125"/></fill>
                    <fill><patternFill patternType="solid"><fgColor rgb="FF1C3934"/></patternFill></fill>
                  </fills>
                  <borders count="2">
                    <border><left/><right/><top/><bottom/><diagonal/></border>
                    <border>
                      <left style="thin"><color rgb="FFD5DBE3"/></left>
                      <right style="thin"><color rgb="FFD5DBE3"/></right>
                      <top style="thin"><color rgb="FFD5DBE3"/></top>
                      <bottom style="thin"><color rgb="FFD5DBE3"/></bottom>
                    </border>
                  </borders>
                  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                  <cellXfs count="3">
                    <xf numFmtId="0" fontId="0" fillId="0" borderId="1" applyBorder="1"/>
                    <xf numFmtId="0" fontId="1" fillId="2" borderId="1" applyFont="1" applyFill="1" applyBorder="1"/>
                    <xf numFmtId="164" fontId="0" fillId="0" borderId="1" applyNumberFormat="1" applyBorder="1"/>
                  </cellXfs>
                </styleSheet>
                """);

            WriteEntry(zip, "xl/worksheets/sheet1.xml", BuildSheetXml(headers, rows));
        }

        return ms.ToArray();
    }

    public static byte[] BuildTablePdf(
        string title,
        string subtitle,
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);

        var landscape = headers.Count >= 7;
        const double left = 32;
        var right = (landscape ? PdfPage.Height : PdfPage.Width) - 32;
        const double topStart = 36;
        var bottomLimit = (landscape ? PdfPage.Width : PdfPage.Height) - 54;
        var footerLineY = (landscape ? PdfPage.Width : PdfPage.Height) - 36;
        var footerTextY = (landscape ? PdfPage.Width : PdfPage.Height) - 30;
        var widthTotal = right - left;
        var colCount = Math.Max(1, headers.Count);
        var colWidth = widthTotal / colCount;

        var pdf = new PdfBuilder { Title = title, Author = "GIB Framework" };
        PdfPage? page = null;
        double y = 0;

        void StartPage(bool first)
        {
            page = pdf.AddPage(landscape);
            y = topStart;
            if (first)
            {
                page.Text(left, y, title, 13, bold: true, color: (0.11, 0.22, 0.20));
                y += 18;
                if (!string.IsNullOrWhiteSpace(subtitle))
                {
                    page.Text(left, y, subtitle, 8.5, gray: 0.42);
                    y += 14;
                }
                y += 4;
            }

            page.Rect(left, y, widthTotal, 20, (0.11, 0.22, 0.20));
            for (var c = 0; c < headers.Count; c++)
            {
                var cx = left + (c * colWidth);
                var headerText = FitSingleLine(headers[c], colWidth - 6, 7.5, bold: true);
                page.Text(cx + 3, y + 6, headerText, 7.5, bold: true, color: (1, 1, 1));
            }
            y += 20;
        }

        StartPage(first: true);
        var rowIndex = 0;
        foreach (var row in rows)
        {
            var wrappedCols = new List<string[]>(headers.Count);
            var maxLines = 1;
            for (var c = 0; c < headers.Count; c++)
            {
                var cell = c < row.Count ? row[c] ?? string.Empty : string.Empty;
                var lines = PdfText.Wrap(cell, colWidth - 6, 7.2).Take(4).ToArray();
                if (lines.Length == 0) lines = [string.Empty];
                wrappedCols.Add(lines);
                if (lines.Length > maxLines) maxLines = lines.Length;
            }

            var rowHeight = Math.Max(16, (maxLines * 9.5) + 6);
            if (y + rowHeight > bottomLimit)
            {
                StartPage(first: false);
            }

            if (rowIndex % 2 == 1)
            {
                page!.Rect(left, y, widthTotal, rowHeight, (0.97, 0.96, 0.94));
            }

            page!.StrokeRect(left, y, widthTotal, rowHeight, 0.45, 0.82);
            for (var c = 0; c < headers.Count; c++)
            {
                var cx = left + (c * colWidth);
                if (c > 0) page.Line(cx, y, cx, y + rowHeight, 0.45, 0.85);
                var lines = wrappedCols[c];
                for (var li = 0; li < lines.Length; li++)
                {
                    page.Text(cx + 3, y + 4 + (li * 9.5), lines[li], 7.2, gray: 0.14);
                }
            }

            y += rowHeight;
            rowIndex++;
        }

        var stamp = TurkeyTime.ToTurkey(DateTimeOffset.UtcNow).ToString("dd.MM.yyyy HH:mm", Tr);
        var pageCount = pdf.Pages.Count;
        for (var i = 0; i < pageCount; i++)
        {
            var p = pdf.Pages[i];
            p.Line(left, footerLineY, right, footerLineY, 0.5, 0.85);
            p.Text(left, footerTextY, $"GIB Framework · {stamp} · Toplam {rows.Count} kayıt", 7, gray: 0.48);
            p.TextRight(right, footerTextY, $"Sayfa {i + 1} / {pageCount}", 7, gray: 0.48);
        }

        return pdf.Build();
    }

    private static string BuildSheetXml(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        var colWidths = new double[headers.Count];
        for (var c = 0; c < headers.Count; c++)
        {
            colWidths[c] = Math.Max(12, Math.Min(48, (headers[c]?.Length ?? 0) + 4));
        }

        foreach (var row in rows)
        {
            for (var c = 0; c < headers.Count && c < row.Count; c++)
            {
                var len = (FormatDisplay(row[c])?.Length ?? 0) + 3;
                if (len > colWidths[c]) colWidths[c] = Math.Min(54, len);
            }
        }

        var sb = new StringBuilder(4096);
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><cols>""");
        for (var c = 0; c < colWidths.Length; c++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{colWidths[c]:0.##}\" customWidth=\"1\"/>");
        }
        sb.Append("</cols><sheetData>");

        sb.Append("<row r=\"1\" ht=\"22\" customHeight=\"1\">");
        for (var c = 0; c < headers.Count; c++)
        {
            var addr = ColName(c) + "1";
            sb.Append($"<c r=\"{addr}\" s=\"1\" t=\"inlineStr\"><is><t>{EscapeXml(headers[c] ?? string.Empty)}</t></is></c>");
        }
        sb.Append("</row>");

        for (var r = 0; r < rows.Count; r++)
        {
            var rowNum = r + 2;
            sb.Append(CultureInfo.InvariantCulture, $"<row r=\"{rowNum}\">");
            var row = rows[r];
            for (var c = 0; c < headers.Count; c++)
            {
                var val = c < row.Count ? row[c] : null;
                var addr = ColName(c) + rowNum.ToString(CultureInfo.InvariantCulture);
                switch (val)
                {
                    case decimal dec:
                        sb.Append(CultureInfo.InvariantCulture, $"<c r=\"{addr}\" s=\"2\"><v>{dec}</v></c>");
                        break;
                    case double dbl when !double.IsNaN(dbl) && !double.IsInfinity(dbl):
                        sb.Append(CultureInfo.InvariantCulture, $"<c r=\"{addr}\" s=\"2\"><v>{dbl}</v></c>");
                        break;
                    case int i:
                        sb.Append(CultureInfo.InvariantCulture, $"<c r=\"{addr}\" s=\"0\"><v>{i}</v></c>");
                        break;
                    case long l:
                        sb.Append(CultureInfo.InvariantCulture, $"<c r=\"{addr}\" s=\"0\"><v>{l}</v></c>");
                        break;
                    case DateTimeOffset dto:
                        sb.Append($"<c r=\"{addr}\" s=\"0\" t=\"inlineStr\"><is><t>{EscapeXml(TurkeyTime.ToTurkey(dto).ToString("dd.MM.yyyy HH:mm", Tr))}</t></is></c>");
                        break;
                    case DateOnly d:
                        sb.Append($"<c r=\"{addr}\" s=\"0\" t=\"inlineStr\"><is><t>{EscapeXml(d.ToString("dd.MM.yyyy", Tr))}</t></is></c>");
                        break;
                    default:
                        sb.Append($"<c r=\"{addr}\" s=\"0\" t=\"inlineStr\"><is><t>{EscapeXml(NeutralizeExcelFormula(FormatDisplay(val) ?? string.Empty))}</t></is></c>");
                        break;
                }
            }
            sb.Append("</row>");
        }

        sb.Append("</sheetData>");
        if (headers.Count > 0)
        {
            var lastCol = ColName(headers.Count - 1);
            var lastRow = Math.Max(1, rows.Count + 1);
            sb.Append(CultureInfo.InvariantCulture, $"<autoFilter ref=\"A1:{lastCol}{lastRow}\"/>");
        }
        sb.Append("</worksheet>");
        return sb.ToString();
    }

    public static string NeutralizeExcelFormula(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var first = text[0];
        if (first is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            return "'" + text;
        }
        return text;
    }

    private static string? FormatDisplay(object? val) => val switch
    {
        null => string.Empty,
        decimal d => d.ToString("N2", Tr),
        double d => d.ToString("N2", Tr),
        DateTimeOffset dto => TurkeyTime.ToTurkey(dto).ToString("dd.MM.yyyy HH:mm", Tr),
        DateOnly d => d.ToString("dd.MM.yyyy", Tr),
        bool b => b ? "Evet" : "Hayır",
        _ => val.ToString(),
    };

    private static string ColName(int index)
    {
        var name = new StringBuilder();
        var n = index;
        while (n >= 0)
        {
            name.Insert(0, (char)('A' + (n % 26)));
            n = (n / 26) - 1;
        }
        return name.ToString();
    }

    private static string FitSingleLine(string text, double maxWidth, double size, bool bold)
    {
        var wrapped = PdfText.Wrap(text, maxWidth, size, bold).FirstOrDefault();
        return wrapped ?? string.Empty;
    }

    private static string SanitizeSheetName(string? input)
    {
        var cleaned = new string([.. (input ?? "Rapor").Where(c => c is not (':' or '\\' or '/' or '?' or '*' or '[' or ']'))]).Trim();
        if (cleaned.Length == 0) cleaned = "Rapor";
        return cleaned.Length > 31 ? cleaned[..31] : cleaned;
    }

    private static string EscapeXml(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var filtered = string.Concat(s.EnumerateRunes()
            .Where(r => !r.IsBmp || XmlConvert.IsXmlChar((char)r.Value))
            .Select(r => r.ToString()));
        return System.Net.WebUtility.HtmlEncode(filtered);
    }

    private static void WriteEntry(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
