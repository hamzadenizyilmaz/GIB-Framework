using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using GIBFramework.Base.Extensions;
using GIBFramework.DAL;
using GIBFramework.DAL.Invoices;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Documents;
using GIBFramework.Services.Incoming;
using GIBFramework.Services.Invoices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Controllers;

public sealed record ArchiveDocumentRow(
    Guid Id,
    string Source,
    string? DocumentNumber,
    string? Ettn,
    string DocumentType,
    string Status,
    string PartyTitle,
    string? PartyTaxId,
    DateTimeOffset Date,
    decimal PayableAmount,
    string Currency,
    bool HasSignedXml,
    string? SignedSha256,
    bool? SignaturePresent = null,
    bool? SignatureValid = null,
    EttnStatus? EttnStatus = null);

public sealed record XmlImportInspectRequest(string? XmlContent, bool SaveAsIncoming = false);

public sealed record XmlImportInspectResult(
    bool Valid,
    string RootElement,
    string? Uuid,
    string? DocumentId,
    string? IssueDate,
    string? ProfileId,
    string? InvoiceTypeCode,
    string? SenderTitle,
    string? SenderTaxId,
    string? ReceiverTitle,
    string? ReceiverTaxId,
    decimal? PayableAmount,
    string? Currency,
    Guid? SavedIncomingId);

[ApiController]
[Route("v3/api/documents-archive")]
[Authorize(Policy = Policies.InvoiceRead)]
public sealed class DocumentsArchiveController(
    SqlConnectionFactory connections,
    InvoiceService invoices,
    IncomingInvoiceService incoming,
    IAuditTrail audit,
    ITenantContext context) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? view,
        [FromQuery] string? q,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] int take = 300,
        CancellationToken ct = default)
    {
        var tenantId = context.RequireTenant();
        var rows = await QueryAsync(tenantId, view, q, from, to, Math.Clamp(take, 1, 1000), ct);
        return Ok(rows);
    }

    [HttpGet("{id:guid}/xml")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    public async Task<IActionResult> DownloadXml(Guid id, CancellationToken ct)
    {
        var invoice = await invoices.GetAsync(id, ct);
        var (bytes, _) = await invoices.GetBestXmlAsync(invoice, ct);
        return File(bytes, "application/xml", $"{Services.Messaging.InvoiceDocumentService.FileBaseName(invoice)}.xml");
    }

    [HttpGet("export")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    public async Task<IActionResult> Export(
        [FromQuery] string? view,
        [FromQuery] string? q,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string format = "xlsx",
        CancellationToken ct = default)
    {
        var tenantId = context.RequireTenant();
        var rows = await QueryAsync(tenantId, view, q, from, to, ExportService.RowLimit + 1, ct);
        ExportService.RequireSize(rows.Count);

        if (string.Equals(format, "zip", StringComparison.OrdinalIgnoreCase))
        {
            if (rows.Count(r => r.Source == "Outgoing") > 100)
                throw new ValidationFailedException("ZIP_LIMIT", "ZIP en fazla 100 giden belge içerebilir. Filtreyi daraltın.", []);
            using var ms = new MemoryStream();
            var skipped = new List<string>();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                var exported = 0;
                foreach (var r in rows.Where(x => x.Source == "Outgoing").Take(100))
                {
                    try
                    {
                        var inv = await invoices.GetAsync(r.Id, ct);
                        var (bytes, _) = await invoices.GetBestXmlAsync(inv, ct);
                        var entry = zip.CreateEntry($"{Services.Messaging.InvoiceDocumentService.FileBaseName(inv)}.xml", CompressionLevel.Optimal);
                        await using var s = entry.Open();
                        await s.WriteAsync(bytes, ct);
                        exported++;
                    }
                    catch (Exception ex) when (ex is DomainException or NotFoundException or IOException or InvalidOperationException)
                    {
                        skipped.Add($"{r.DocumentNumber ?? r.Id.ToString("N")}: {ex.Message}");
                    }
                }
                if (skipped.Count > 0)
                {
                    var errEntry = zip.CreateEntry("eksik-belgeler.txt");
                    await using var sw = new StreamWriter(errEntry.Open(), Encoding.UTF8);
                    foreach (var line in skipped)
                    {
                        await sw.WriteLineAsync(line);
                    }
                }
                if (exported == 0)
                {
                    var readme = zip.CreateEntry("bilgi.txt");
                    await using var sw = new StreamWriter(readme.Open(), Encoding.UTF8);
                    await sw.WriteLineAsync("Seçilen filtrede indirilebilir giden UBL-TR XML belgesi bulunamadı.");
                }
            }
            await audit.AppendAsync(new AuditEntry("DOCUMENTS_BULK_ZIP_EXPORTED", "DocumentArchive", tenantId.ToString(), Data: new { view, Count = rows.Count }), null, ct);
            return File(ms.ToArray(), "application/zip", $"gib-belge-arsivi-{DateTime.UtcNow:yyyyMMddHHmm}.zip");
        }

        var headers = new[] { "Kaynak", "Belge No", "ETTN", "ETTN Durumu", "Tür", "Durum", "Taraf", "VKN/TCKN", "Tarih", "Tutar", "Birim", "İmza Durumu" };
        var tableRows = rows.Select(x => (IReadOnlyList<object?>)[
            x.Source == "Outgoing" ? "Giden Fatura" : "Gelen / Yanıt",
            x.DocumentNumber ?? "-",
            x.Ettn is null || x.EttnStatus is { } known && !Ettn.IsKnownToGib(known) ? "-" : x.Ettn,
            x.EttnStatus is { } ettn ? Ettn.Label(ettn) : "Gelen belge",
            x.DocumentType,
            x.Status,
            x.PartyTitle,
            x.PartyTaxId ?? "-",
            x.Date.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
            x.PayableAmount,
            x.Currency,
            x.SignaturePresent == false ? "İmza yok" : x.HasSignedXml ? "İmzalı (XAdES)" : "İmza doğrulanmadı",
        ]).ToList();

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var pdfRows = tableRows.Select(r => (IReadOnlyList<string>)[.. r.Select(v => v?.ToString() ?? "-")]).ToList();
            return File(ExportService.BuildTablePdf("Elektronik Belge Arşivi", "UBL-TR / PDF / İmzalı Belge Listesi", headers, pdfRows), "application/pdf", "belge-arsivi.pdf");
        }

        return File(ExportService.BuildXlsx("Belge Arşivi", headers, tableRows),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "belge-arsivi.xlsx");
    }

    [HttpPost("import-xml")]
    [Authorize(Policy = Policies.IncomingManage)]
    [RequestSizeLimit(IncomingInvoiceService.MaxBytes)]
    public async Task<IActionResult> ImportXml([FromBody] XmlImportInspectRequest req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (string.IsNullOrWhiteSpace(req.XmlContent))
            throw new ValidationFailedException("XML_EMPTY", "UBL-TR XML içeriği boş olamaz.", []);

        XDocument doc;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersFromEntities = 1024 };
            using var sr = new StringReader(req.XmlContent);
            using var xr = XmlReader.Create(sr, settings);
            doc = XDocument.Load(xr, LoadOptions.None);
        }
        catch (Exception ex)
        {
            throw new ValidationFailedException("XML_INVALID", $"Geçersiz XML yapısı: {ex.Message}", []);
        }

        var root = doc.Root ?? throw new ValidationFailedException("XML_EMPTY_ROOT", "XML kök öğesi bulunamadı.", []);
        var rootName = root.Name.LocalName;
        string? FirstVal(params string[] localNames)
        {
            foreach (var name in localNames)
            {
                var found = root.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
                if (!string.IsNullOrWhiteSpace(found)) return found.Trim();
            }
            return null;
        }

        string? FindPartyTitle(string partyElement)
        {
            var p = root.Descendants().FirstOrDefault(e => e.Name.LocalName == partyElement);
            return p?.Descendants().FirstOrDefault(e => e.Name.LocalName is "Name" or "RegistrationName")?.Value?.Trim();
        }

        string? FindPartyTaxId(string partyElement)
        {
            var p = root.Descendants().FirstOrDefault(e => e.Name.LocalName == partyElement);
            return p?.Descendants().FirstOrDefault(e => e.Name.LocalName == "ID" && e.Attribute("schemeID")?.Value is "VKN" or "TCKN")?.Value?.Trim()
                ?? p?.Descendants().FirstOrDefault(e => e.Name.LocalName == "ID")?.Value?.Trim();
        }

        var payableEl = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "PayableAmount");
        decimal? payable = decimal.TryParse(payableEl?.Value.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        var currency = payableEl?.Attribute("currencyID")?.Value ?? FirstVal("DocumentCurrencyCode");

        var recognized = rootName is "Invoice" or "ApplicationResponse" or "DespatchAdvice" or "ReceiptAdvice";
        var complete = recognized && !string.IsNullOrWhiteSpace(FirstVal("ID"))
            && DateOnly.TryParseExact(FirstVal("IssueDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            && (rootName != "Invoice" || (payable.HasValue && !string.IsNullOrWhiteSpace(currency)));
        if (req.SaveAsIncoming && (!complete || rootName != "Invoice"))
            throw new ValidationFailedException("XML_INVOICE_INCOMPLETE", "Fatura bilgileri eksik veya belge türü desteklenmiyor.", []);
        Guid? savedId = null;
        if (req.SaveAsIncoming && rootName == "Invoice")
        {
            var inc = await incoming.ReceiveAsync(Encoding.UTF8.GetBytes(req.XmlContent), "ManualXmlImport", ct);
            savedId = inc.Id;
        }

        await audit.AppendAsync(new AuditEntry("XML_INSPECTED", "DocumentArchive", FirstVal("UUID") ?? "-", Data: new { rootName, Saved = savedId.HasValue }), null, ct);

        return Ok(new XmlImportInspectResult(
            Valid: complete,
            RootElement: rootName,
            Uuid: FirstVal("UUID"),
            DocumentId: FirstVal("ID"),
            IssueDate: FirstVal("IssueDate"),
            ProfileId: FirstVal("ProfileID"),
            InvoiceTypeCode: FirstVal("InvoiceTypeCode"),
            SenderTitle: FindPartyTitle("AccountingSupplierParty"),
            SenderTaxId: FindPartyTaxId("AccountingSupplierParty"),
            ReceiverTitle: FindPartyTitle("AccountingCustomerParty"),
            ReceiverTaxId: FindPartyTaxId("AccountingCustomerParty"),
            PayableAmount: payable,
            Currency: currency,
            SavedIncomingId: savedId));
    }

    private async Task<List<ArchiveDocumentRow>> QueryAsync(
        Guid tenantId,
        string? view,
        string? q,
        DateOnly? from,
        DateOnly? to,
        int take,
        CancellationToken ct)
    {
        var v = (view ?? "all").Trim().ToLowerInvariant();
        var list = new List<ArchiveDocumentRow>();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);

        if (v is not ("responses" or "incoming"))
        {
            await using var cmd = conn.Command($$"""
                SELECT TOP (@take)
                    i.Id, DocumentNumber, DraftNumber, Ettn, DocumentType, Status,
                    ISNULL(CustomerTitle, CustomerTaxId) AS CustomerTitle,
                    CustomerTaxId, COALESCE(TransmittedAt, SignedAt, CreatedAt) AS DocDate,
                    PayableAmount, Currency, SignedXmlSha256, JSON_VALUE(i.ContentJson, '$.issuanceChannel') AS Channel,
                    {{DAL.Invoices.InvoiceRepository.EttnColumns}}
                  FROM dbo.Invoices i
                 WHERE TenantId = @t
                   AND (@signedOnly = 0 OR SignedXmlSha256 IS NOT NULL)
                   AND (@q IS NULL OR DocumentNumber LIKE @q OR DraftNumber LIKE @q OR CustomerTitle LIKE @q OR CustomerTaxId LIKE @q OR CAST(Ettn AS nvarchar(50)) LIKE @q)
                   AND (@from IS NULL OR COALESCE(TransmittedAt, SignedAt, CreatedAt) >= @from)
                   AND (@to IS NULL OR COALESCE(TransmittedAt, SignedAt, CreatedAt) < @to)
                 ORDER BY DocDate DESC, Id DESC
                """);
            cmd.With("@take", Math.Clamp(take, 1, ExportService.RowLimit + 1))
                .With("@t", tenantId)
                .With("@signedOnly", v == "signed")
                .With("@q", SqlExtensions.LikePattern(q))
                .With("@from", from is { } start ? new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(3)) : (DateTimeOffset?)null)
                .With("@to", to is { } end && end < DateOnly.MaxValue ? new DateTimeOffset(end.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(3)) : (DateTimeOffset?)null);

            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var sha = r.GetNullableString("SignedXmlSha256");
                list.Add(new ArchiveDocumentRow(
                    r.Get<Guid>("Id"),
                    "Outgoing",
                    r.GetNullableString("DocumentNumber") ?? r.Get<string>("DraftNumber"),
                    r.Get<Guid>("Ettn").ToString(),
                    r.Get<string>("DocumentType"),
                    r.Get<string>("Status"),
                    r.Get<string>("CustomerTitle"),
                    r.GetNullableString("CustomerTaxId"),
                    r.Get<DateTimeOffset>("DocDate"),
                    r.Get<decimal>("PayableAmount"),
                    r.Get<string>("Currency"),
                    !string.IsNullOrEmpty(sha),
                    sha,
                    EttnStatus: DAL.Invoices.InvoiceRepository.ReadEttnStatus(r, DAL.Invoices.InvoiceRepository.ReadChannel(r), Enum.Parse<DocumentStatus>(r.Get<string>("Status")))));
            }
        }

        if (v is "all" or "incoming" or "xml")
        {
            await using var incCmd = conn.Command("""
                SELECT TOP (@take) Id, Ettn, DocumentNumber, SupplierTitle, SupplierTaxId, Status, PayableAmount, Currency, ReceivedAt, SignaturePresent, SignatureValid
                  FROM dbo.IncomingInvoices
                 WHERE TenantId = @t
                   AND (@q IS NULL OR DocumentNumber LIKE @q OR SupplierTitle LIKE @q OR SupplierTaxId LIKE @q OR CAST(Ettn AS nvarchar(50)) LIKE @q)
                   AND (@from IS NULL OR ReceivedAt >= @from)
                   AND (@to IS NULL OR ReceivedAt < @to)
                 ORDER BY ReceivedAt DESC, Id DESC
                """);
            incCmd.With("@take", Math.Clamp(take, 1, ExportService.RowLimit + 1))
                .With("@t", tenantId)
                .With("@q", SqlExtensions.LikePattern(q))
                .With("@from", from is { } start ? new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(3)) : (DateTimeOffset?)null)
                .With("@to", to is { } end && end < DateOnly.MaxValue ? new DateTimeOffset(end.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(3)) : (DateTimeOffset?)null);

            await using var ir = await incCmd.ExecuteReaderAsync(ct);
            while (await ir.ReadAsync(ct))
            {
                list.Add(new ArchiveDocumentRow(
                    ir.Get<Guid>("Id"),
                    "Incoming",
                    ir.GetNullableString("DocumentNumber"),
                    ir.Get<Guid>("Ettn").ToString(),
                    "Gelen e-Fatura",
                    ir.Get<string>("Status"),
                    ir.GetNullableString("SupplierTitle") ?? "-",
                    ir.GetNullableString("SupplierTaxId"),
                    ir.Get<DateTimeOffset>("ReceivedAt"),
                    ir.Get<decimal>("PayableAmount"),
                    ir.Get<string>("Currency"),
                    ir.Get<bool>("SignaturePresent") && ir.Get<bool>("SignatureValid"),
                    null, ir.Get<bool>("SignaturePresent"), ir.Get<bool>("SignatureValid")));
            }
        }

        return list.OrderByDescending(x => x.Date).Take(Math.Clamp(take, 1, ExportService.RowLimit + 1)).ToList();
    }
}
