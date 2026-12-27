using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace GIBFramework.Services.EArchive;

public sealed record EArchiveCancellation(Invoice Invoice, DateOnly Date);

public sealed record EArchiveObjection(Invoice Invoice, InvoiceAction Action);

/// <summary>Resmî eArsiv.xsd (paket v1.21) sırasına göre imzasız eArsivRaporu belgesini üretir.</summary>
public static class EArchiveReportWriter
{
    public static readonly XNamespace Ns = "http://earsiv.efatura.gov.tr";

    /// <summary>vergiKodu 0015: Katma Değer Vergisi.</summary>
    private const string VatCode = "0015";

    public static XmlDocument Write(EArchiveReport report, IReadOnlyList<Invoice> invoices, IReadOnlyList<EArchiveCancellation> cancellations,
        IReadOnlyList<EArchiveObjection> objections, Func<Invoice, string> invoiceUrl)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(invoices);
        ArgumentNullException.ThrowIfNull(cancellations);
        ArgumentNullException.ThrowIfNull(objections);
        ArgumentNullException.ThrowIfNull(invoiceUrl);

        var date = Date(report.PeriodDate);
        var root = new XElement(Ns + "eArsivRaporu",
            new XAttribute(XNamespace.Xmlns + "earsiv", Ns),
            E("baslik",
                E("versiyon", "1.0"),
                E("mukellef", TaxId(report.TaxId)),
                E("hazirlayan", TaxId(report.TaxId)),
                E("raporNo", report.Id.ToString("D")),
                E("donemBaslangicTarihi", date),
                E("donemBitisTarihi", date),
                E("bolumBaslangicTarihi", date),
                E("bolumBitisTarihi", date),
                E("bolumNo", report.SectionNo.ToString(CultureInfo.InvariantCulture))),
            invoices.Select(i => InvoiceElement(i, invoiceUrl(i))),
            cancellations.Select(c => E("faturaIptal",
                E("faturaNo", c.Invoice.DocumentNumber!),
                E("iptalTarihi", Date(c.Date)),
                E("toplamTutar", Money(c.Invoice.Totals.TaxExclusiveAmount)))),
            objections.Select(o => E("faturaItiraz",
                E("belgeNo", o.Invoice.DocumentNumber!),
                E("itirazBelgeTarihi", Date(o.Action.NotificationDate ?? DateOnly.FromDateTime(TurkeyTime.ToTurkey(o.Action.CreatedAt).DateTime))),
                E("itirazBelgeNo", o.Action.ReferenceNumber ?? string.Empty),
                E("itirazYontemi", o.Action.Method ?? string.Empty),
                E("aciklama", o.Action.Reason.Length <= 255 ? o.Action.Reason : o.Action.Reason[..255]))));

        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using (var reader = new XDocument(root).CreateReader())
        {
            document.Load(reader);
        }
        document.InsertBefore(document.CreateXmlDeclaration("1.0", "UTF-8", null), document.DocumentElement);
        return document;
    }

    private static XElement InvoiceElement(Invoice invoice, string url)
    {
        var totals = invoice.Totals;
        var issued = invoice.SignedAt ?? throw new DomainException("EARSIV_REPORT_INVALID", $"{invoice.DocumentNumber} numaralı belgenin imza zamanı kayıtlı değil.");
        return E("fatura",
            E("faturaNo", invoice.DocumentNumber!),
            E("faturaUUID", invoice.Uuid.ToString("D")),
            E("faturaTip", invoice.TypeCode.ToString()),
            E("gonderimSekli", string.Equals(invoice.SendingType, "KAGIT", StringComparison.OrdinalIgnoreCase) ? "KAGIT" : "ELEKTRONIK"),
            E("dosyaAdi", invoice.DocumentNumber + ".xml"),
            E("ozetDeger", invoice.SignedXmlSha256!),
            E("duzenlenmeTarihi", Date(invoice.IssueDate)),
            E("duzenlenmeZamani", invoice.IssueTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
            E("toplamTutar", Money(totals.TaxExclusiveAmount)),
            E("toplamIskonto", Money(totals.AllowanceTotalAmount)),
            E("odenecekTutar", Money(totals.PayableAmount)),
            E("paraBirimi", invoice.Currency),
            E("dovizKuru", (invoice.Currency == "TRY" ? 1m : invoice.ExchangeRate ?? 0m).ToString("0.000000", CultureInfo.InvariantCulture)),
            E("faturaUrl", url),
            E("vergiBilgisi",
                E("vergilerToplami", Money(totals.VatTotal)),
                totals.VatSubtotals.Count == 0
                    ? Tax(totals.TaxExclusiveAmount, VatCode, 0, 0)
                    : totals.VatSubtotals.Select(t => Tax(t.TaxableAmount, t.TaxTypeCode, t.TaxAmount, t.Percent)),
                totals.WithholdingSubtotals.Select(w => E("tevkifat",
                    E("tevkifatKodu", w.Code),
                    E("tevkifatTutari", Money(w.TaxAmount)),
                    E("tevkifatOrani", Rate(w.Percent))))),
            E("aliciBilgileri", Person(invoice.Customer.TaxId, DisplayName(invoice.Customer))),
            invoice.InternetSale is { } sale ? InternetSaleElement(sale) : null,
            E("imzaZamani", TurkeyTime.ToTurkey(issued).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)));
    }

    private static XElement InternetSaleElement(InternetSale sale) => E("internetSatisBilgi",
        E("webAdresi", sale.WebAddress!),
        E("odemeSekli", sale.OfficialPaymentMethod),
        string.IsNullOrWhiteSpace(sale.PaymentAgent) ? null : E("odemeAracisiAdi", sale.PaymentAgent),
        sale.PaymentDate is { } paid ? E("odemeTarihi", Date(paid)) : null,
        E("gonderiBilgileri",
            E("gonderimTarihi", Date(sale.ShipmentDate!.Value)),
            E("gonderiTasiyan", Person(sale.CarrierTaxId!, sale.CarrierTitle!))));

    private static XElement Tax(decimal taxable, string code, decimal amount, decimal percent) => E("vergi",
        E("matrah", Money(taxable)), E("vergiKodu", code), E("vergiTutari", Money(amount)), E("vergiOrani", Rate(percent)));

    private static XElement Person(string taxId, string name) => taxId.Length == 10
        ? E("tuzelKisi", E("vkn", taxId), E("unvan", name))
        : E("gercekKisi", E("tckn", taxId), E("adiSoyadi", name));

    private static string DisplayName(InvoiceParty party) =>
        party.TaxId.Length == 11 && !string.IsNullOrWhiteSpace(party.FirstName) && !string.IsNullOrWhiteSpace(party.FamilyName)
            ? $"{party.FirstName} {party.FamilyName}"
            : party.Title;

    private static XElement TaxId(string value) => E(value.Length == 10 ? "vkn" : "tckn", value);

    private static XElement E(string name, params object?[] content) => new(Ns + name, content);

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Rate(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
