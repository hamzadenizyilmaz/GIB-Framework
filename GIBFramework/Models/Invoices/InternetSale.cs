using System.Globalization;

namespace GIBFramework.Models.Invoices;

/// <summary>İnternet satışında faturada ve e-Arşiv raporunun internetSatisBilgi alanında zorunlu olan bilgiler.</summary>
public sealed class InternetSale
{
    public const string OtherPayment = "DIGER";

    /// <summary>Resmî eArsiv.xsd odemeTip değerleri; anahtarlar API'de kullanılan sade adlardır.</summary>
    public static IReadOnlyDictionary<string, (string Official, string Label)> PaymentMethods { get; } =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["KART"] = ("KREDIKARTI/BANKAKARTI", "Kredi kartı / banka kartı"),
            ["HAVALE"] = ("EFT/HAVALE", "EFT / havale"),
            ["KAPIDAODEME"] = ("KAPIDAODEME", "Kapıda ödeme"),
            ["ODEMEARACISI"] = ("ODEMEARACISI", "Ödeme aracısı"),
            [OtherPayment] = ("DIGER - ", "Diğer"),
        };

    public string? WebAddress { get; set; }

    public string? PaymentMethod { get; set; }

    /// <summary>Ödeme yöntemi "Diğer" ise açıklaması.</summary>
    public string? PaymentDescription { get; set; }

    public string? PaymentAgent { get; set; }

    public DateOnly? PaymentDate { get; set; }

    public DateOnly? ShipmentDate { get; set; }

    public string? CarrierTaxId { get; set; }

    public string? CarrierTitle { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string OfficialPaymentMethod => PaymentMethods[PaymentMethod!].Official + (PaymentMethod == OtherPayment ? PaymentDescription!.Trim() : string.Empty);

    /// <summary>Resmî şema ve Schematron koşulları; boş liste bilgilerin rapora yazılabileceğini gösterir.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (WebAddress is not { Length: >= 2 }) problems.Add("Satışın yapıldığı web adresi zorunludur.");
        if (PaymentMethod is null || !PaymentMethods.ContainsKey(PaymentMethod)) problems.Add("Ödeme şekli seçilmelidir.");
        else if (PaymentMethod == OtherPayment && string.IsNullOrWhiteSpace(PaymentDescription)) problems.Add("Diğer ödeme şeklinin açıklaması zorunludur.");
        else if (PaymentMethod == "ODEMEARACISI" && string.IsNullOrWhiteSpace(PaymentAgent)) problems.Add("Ödeme aracısının adı zorunludur.");
        else if (PaymentMethod is not ("KAPIDAODEME" or OtherPayment) && PaymentDate is null) problems.Add("Bu ödeme şeklinde ödeme tarihi zorunludur.");
        if (ShipmentDate is null) problems.Add("Gönderim tarihi zorunludur.");
        if (!TaxIdentifier.TryParse(CarrierTaxId, out _, out _)) problems.Add("Gönderiyi taşıyanın VKN/TCKN bilgisi geçerli olmalıdır.");
        if (CarrierTitle is not { Length: >= 2 }) problems.Add("Gönderiyi taşıyanın unvanı veya adı soyadı zorunludur.");
        return problems;
    }

    /// <summary>Faturanın üzerinde gösterilecek satırlar.</summary>
    public IEnumerable<string> Notes()
    {
        static string Date(DateOnly value) => value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        yield return $"Bu satış internet üzerinden yapılmıştır. Web adresi: {WebAddress}";
        var method = PaymentMethod is not null && PaymentMethods.TryGetValue(PaymentMethod, out var known) ? known.Label : PaymentMethod;
        yield return $"Ödeme şekli: {method}{(string.IsNullOrWhiteSpace(PaymentDescription) ? "" : $" ({PaymentDescription})")}"
            + (string.IsNullOrWhiteSpace(PaymentAgent) ? "" : $" · Ödeme aracısı: {PaymentAgent}")
            + (PaymentDate is { } paid ? $" · Ödeme tarihi: {Date(paid)}" : "");
        yield return $"Gönderiyi taşıyan: {CarrierTitle} (VKN/TCKN {CarrierTaxId})" + (ShipmentDate is { } sent ? $" · Gönderim tarihi: {Date(sent)}" : "");
    }
}
