using System.IO.Compression;
using System.Xml;
using System.Xml.Schema;
using GIBFramework.Models.Evidence;
using GIBFramework.Services.Ubl;

namespace GIBFramework.Services.Invoices;

/// <summary>
/// Kullanıcının resmî GİB portalında kendisinin düzenleyip imzaladığı belgeyi, portaldan indirdiği imzalı XML ile
/// uygulamadaki onaylı faturaya bağlar. GİB'e hiçbir istek göndermez.
/// </summary>
public sealed class PortalDocumentImportService(
    InvoiceService invoices,
    IXmlSigner signer,
    UblValidator validator,
    IEvidenceVault vault,
    ITenantContext context,
    IHostEnvironment host)
{
    public const int MaxUploadBytes = 10 * 1024 * 1024;
    private const int MaxXmlBytes = 20 * 1024 * 1024;
    private const string ProviderReference = "GIB-PORTAL-MANUAL";

    public async Task<Invoice> ImportAsync(Guid invoiceId, byte[] upload, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(upload);
        var invoice = await invoices.GetAsync(invoiceId, ct);
        var resumable = invoice is { Status: DocumentStatus.Signing, IssuanceChannel: IssuanceChannel.GibPortal };
        if (invoice.Status != DocumentStatus.Approved && !resumable)
        {
            throw new DomainException("INVOICE_STATE", $"Portal belgesi yalnız onaylanmış faturaya bağlanabilir (mevcut: {invoice.Status}).");
        }

        var xml = ReadXml(upload);
        var local = host.IsDevelopment() || host.IsEnvironment(Base.Extensions.ServiceCollectionExtensions.DemoEnvironment);
        XmlDocument document;
        try
        {
            using var stream = new MemoryStream(xml);
            document = UblInvoiceReader.LoadSecure(stream);
        }
        catch (Exception ex) when (ex is XmlException or DomainException or XmlSchemaException)
        {
            throw new ValidationFailedException("XML_INVALID", "Yüklenen dosya okunabilir bir UBL-TR faturası değil.", []);
        }

        var signature = signer.Verify(document, requireTrustedCertificate: !local);
        var summary = UblInvoiceReader.Read(document);
        var problems = Compare(invoice, summary, resumable);
        if (!signature.IsValid)
        {
            problems.Add("SIGNATURE: " + (signature.Problem ?? "İmza doğrulanamadı."));
        }

        problems.AddRange(validator.Validate(document, requireSignature: true)
            .Where(i => i.Severity == FindingSeverity.Error).Select(i => $"{i.Code}: {i.Message}"));
        if (problems.Count > 0)
        {
            throw new ValidationFailedException("PORTAL_DOCUMENT_MISMATCH", "Portal belgesi bu faturaya bağlanamadı; fatura değiştirilmedi.", problems);
        }

        var environment = local ? GibPortalEnvironment.Test : GibPortalEnvironment.Production;
        var ettn = Guid.Parse(summary.Uuid!);
        var manifest = await vault.StoreAsync(invoice.TenantId, invoice.Id, invoice.IssueDate.Year, "signed",
            [
                new EvidenceItem("signed.xml", "application/xml", xml),
                new EvidenceItem("verification.json", "application/json", JsonDefaults.SerializeToUtf8(
                    new { source = "manual-portal-import", environment, signature, importedBy = context.RequireUser() }, indented: true)),
            ],
            RetentionClass.VukDocument, ct);

        if (!resumable)
        {
            await invoices.BeginExternalIssuanceAsync(invoice.Id, IssuanceChannel.GibPortal, environment, ettn, summary.Id,
                "Resmî GİB portalında düzenlenen belge içe aktarılıyor.", new { source = "manual", ettn }, ct);
        }

        return await invoices.CompleteExternalIssuanceAsync(invoice.Id, summary.Id!, Hashing.Sha256Hex(xml), signature.SignerSubject,
            $"{ProviderReference}:{environment}", evidenceVerified: !local,
            new { source = "manual", environment, documentNumber = summary.Id, ettn, manifest.ManifestHash }, ct);
    }

    internal static List<string> Compare(Invoice invoice, UblInvoiceSummary xml, bool sameEttn)
    {
        var problems = new List<string>();
        void Check(bool ok, string field, string? expected, string? actual)
        {
            if (!ok) problems.Add($"{field}: beklenen '{expected}', belgedeki '{actual}'.");
        }

        var validEttn = Guid.TryParse(xml.Uuid, out var ettn) && ettn != Guid.Empty;
        Check(validEttn && (!sameEttn || ettn == invoice.Uuid), "ETTN", sameEttn ? invoice.Uuid.ToString("D") : "geçerli UUID", xml.Uuid);
        Check(!string.IsNullOrWhiteSpace(xml.Id), "Belge numarası", "dolu", xml.Id);
        Check(xml.Supplier.TaxId == invoice.Supplier.TaxId, "Satıcı VKN/TCKN", invoice.Supplier.TaxId, xml.Supplier.TaxId);
        Check(xml.Customer.TaxId == invoice.Customer.TaxId, "Alıcı VKN/TCKN", invoice.Customer.TaxId, xml.Customer.TaxId);
        Check(xml.Currency == invoice.Currency, "Para birimi", invoice.Currency, xml.Currency);
        Check(xml.PayableAmount == invoice.Totals.PayableAmount, "Ödenecek tutar",
            invoice.Totals.PayableAmount.ToString(System.Globalization.CultureInfo.InvariantCulture), xml.PayableAmount?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Check(xml.InvoiceTypeCode == invoice.TypeCode.ToString(), "Fatura tipi", invoice.TypeCode.ToString(), xml.InvoiceTypeCode);
        var archive = xml.ProfileId == nameof(InvoiceProfile.EARSIVFATURA);
        Check(archive == (invoice.DocumentType == EDocumentType.EArsiv), "Belge türü", invoice.DocumentType.ToString(), xml.ProfileId);
        return problems;
    }

    /// <summary>XML dosyasını veya portalın verdiği ZIP içindeki tek XML'i sınırlı boyutta okur.</summary>
    internal static byte[] ReadXml(byte[] upload)
    {
        if (upload.Length is 0 or > MaxUploadBytes)
        {
            throw new ValidationFailedException("INCOMING_SIZE", "Dosya boş veya 10 MB sınırını aşıyor.", []);
        }

        if (!upload.AsSpan().StartsWith("PK\u0003\u0004"u8))
        {
            return upload;
        }

        try
        {
            using var zip = new ZipArchive(new MemoryStream(upload), ZipArchiveMode.Read);
            var entries = zip.Entries.Where(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (entries.Length != 1)
            {
                throw new ValidationFailedException("XML_INVALID", "ZIP dosyasında tek bir fatura XML'i bulunmalıdır.", []);
            }

            using var source = entries[0].Open();
            using var target = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = source.Read(buffer)) > 0)
            {
                if (target.Length + read > MaxXmlBytes)
                {
                    throw new ValidationFailedException("ZIP_LIMIT", "ZIP içindeki XML 20 MB sınırını aşıyor.", []);
                }

                target.Write(buffer, 0, read);
            }

            return target.ToArray();
        }
        catch (InvalidDataException)
        {
            throw new ValidationFailedException("XML_INVALID", "ZIP dosyası bozuk.", []);
        }
    }
}
