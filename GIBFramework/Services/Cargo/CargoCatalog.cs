using System.Globalization;

namespace GIBFramework.Services.Cargo;

public static class CargoCatalog
{

    public static readonly string[] RemovedCarrierCodes =
    [
        "AkmanKargo", "AsilKargo", "CargoX", "InterlineLogistics", "JessanKargo",
        "Kargoist", "KargoTurk", "KozmoKargo", "OfisKurye", "PointGrup",
        "Postrans", "TrendKargo", "VerarKargo", "Kargola",
    ];

    private static readonly string[] RemovedCarrierTokens =
    [
        "akman", "asil", "cargox", "interline", "jessan",
        "kargoist", "kargoturk", "kozmo", "ofis", "point",
        "postrans", "trendkargo", "verar", "kargola",
    ];

    public static bool IsExcludedCarrier(string? codeOrName)
    {
        if (string.IsNullOrWhiteSpace(codeOrName)) return false;
        var norm = NormalizeToken(codeOrName);
        if (norm.Length == 0) return false;
        foreach (var token in RemovedCarrierTokens)
        {
            if (norm == token || norm.Contains(token, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public static string NormalizeToken(string input)
    {
        var lower = input.Trim().ToLower(CultureInfo.GetCultureInfo("tr-TR"));
        Span<char> buf = stackalloc char[lower.Length];
        var len = 0;
        foreach (var ch in lower)
        {
            var mapped = ch switch
            {
                'ı' or 'i' => 'i',
                'ğ' => 'g',
                'ü' => 'u',
                'ş' => 's',
                'ö' => 'o',
                'ç' => 'c',
                _ when char.IsLetterOrDigit(ch) => ch,
                _ => '\0',
            };
            if (mapped != '\0') buf[len++] = mapped;
        }
        return new string(buf[..len]);
    }

    public static IReadOnlyList<CargoCarrierSeed> All { get; } =
    [
        new("Kargonomi", "Kargonomi", "Kargonomi Kargo Aracılık Hizmetleri A.Ş.", null, null, "https://www.kargonomi.com.tr", "https://app.kargonomi.com.tr/api/v1", IsAggregator: true, IsDefault: true),
        new("Navlungo", "Navlungo", "Navlungo Lojistik ve Teknoloji A.Ş.", "Pendik Vergi Dairesi", "6300954627", "https://www.navlungo.com", "https://domestic-api.navlungo.com/v2.1", IsAggregator: true),
        new("ArasKargo", "Aras Kargo", "Aras Kargo Yurt İçi Yurt Dışı Taşımacılık A.Ş.", "Büyük Mükellefler Vergi Dairesi", "0720039666", "https://www.araskargo.com.tr", "https://customerapi.araskargo.com.tr"),
        new("DhlEcommerce", "DHL eCommerce / MNG Kargo", "MNG Kargo Yurtiçi ve Yurtdışı Taşımacılık A.Ş.", "Büyük Mükellefler Vergi Dairesi", "6080712084", "https://www.dhlecommerce.com.tr", "https://api.mngkargo.com.tr/mngapi/api"),
        new("YurticiKargo", "Yurtiçi Kargo", "Yurtiçi Kargo Servisi A.Ş.", "Büyük Mükellefler Vergi Dairesi", "9860008925", "https://www.yurticikargo.com", "https://ws.yurticikargo.com:8443/KOPSWebServices/ShippingOrderDispatcherServices"),
        new("UpsKargo", "UPS Kargo", "UPS Hızlı Kargo Taşımacılığı A.Ş.", "Büyük Mükellefler Vergi Dairesi", "9170014856", "https://www.ups.com/tr", "https://onlinetools.ups.com/api"),
        new("KolayGelsin", "Kolay Gelsin", "Kolay Gelsin Dağıtım Hizmetleri A.Ş.", "Alemdağ Vergi Dairesi", "2910804196", "https://www.kolaygelsin.com", "https://api.kolaygelsin.com"),
        new("PttKargo", "PTT Kargo (PttAVM)", "Posta ve Telgraf Teşkilatı Anonim Şirketi (PTT A.Ş.)", "Ankara Kurumlar Vergi Dairesi", "7320068060", "https://www.ptt.gov.tr", "https://shipment.pttavm.com/api/v1"),
        new("SuratKargo", "Sürat Kargo", "Port Kargo ve Lojistik A.Ş.", "Üsküdar Vergi Dairesi", "7321640262", "https://www.suratkargo.com.tr", "https://api02.suratkargo.com.tr"),
        new("HepsiJet", "hepsiJET", "D Fast Dağıtım Hizmetleri ve Lojistik A.Ş.", "Kağıthane Vergi Dairesi", "2650701090", "https://www.hepsijet.com", "https://integration.hepsijet.com"),
    ];

    public static IReadOnlyList<ShippingProviderCapability> Capabilities { get; } =
    [
        new("Kargonomi", "Kargonomi", true, "BearerToken", ["ApiKey (Bearer Token)", "AccountCode (Warehouse ID - Opsiyonel)", "ApiSecret (Webhook Secret - Opsiyonel)"],
            true, true, true, true, true, true, true,
            "https://www.kargonomi.com.tr/help/api-dokumantasyonu/kargonomi-api/", "CONTRACT_VERIFIED"),
        new("Navlungo", "Navlungo", true, "OAuth2ClientCredentials", ["ApiKey (Client ID)", "ApiSecret (Client Secret)", "AccountCode (Store/Customer ID)"],
            true, false, true, true, true, true, false,
            "https://domestic-docs.navlungo.com/v2-1", "CONTRACT_VERIFIED"),
        new("DhlEcommerce", "DHL eCommerce / MNG Kargo", false, "IbmClientAndJwt", ["AccountCode (Müşteri No)", "ApiKey (X-IBM-Client-Id)", "ApiSecret (Şifre / X-IBM-Client-Secret)"],
            false, false, true, true, true, true, false,
            "https://apizone.mngkargo.com.tr/en/api", "CONTRACT_VERIFIED"),
        new("HepsiJet", "hepsiJET", false, "BasicAndAuthToken", ["ApiKey (Kullanıcı Adı)", "ApiSecret (Şifre)", "AccountCode (Firma Kodu)"],
            false, false, true, true, true, true, false,
            "https://developers.hepsiburada.com/tr/companies/hepsijet", "CONTRACT_VERIFIED"),
        new("PttKargo", "PTT Kargo (PttAVM)", false, "ApiKeyAndAccessToken", ["ApiKey (Api-Key)", "ApiSecret (Access-Token)", "AccountCode (Warehouse ID)"],
            false, false, true, true, true, true, false,
            "https://developers.pttavm.com/tr/kargo-entegrasyonu", "CONTRACT_VERIFIED"),
        new("SuratKargo", "Sürat Kargo", false, "UsernamePassword", ["AccountCode (Cari Kodu)", "ApiKey (Web Servis Kullanıcı Adı)", "ApiSecret (Şifre)"],
            false, false, true, true, true, true, false,
            "https://api02.suratkargo.com.tr/swagger/v2/swagger.json", "CONTRACT_VERIFIED"),
        new("UpsKargo", "UPS Kargo", false, "OAuth2ClientCredentials", ["ApiKey (Client ID)", "ApiSecret (Client Secret)", "AccountCode (Shipper/Account No)"],
            true, false, true, true, true, true, false,
            "https://developer.ups.com/", "CONTRACT_VERIFIED"),
        new("YurticiKargo", "Yurtiçi Kargo", false, "KopsSoapCredentials", ["ApiKey (WS Kullanıcı Adı)", "ApiSecret (WS Şifre)", "AccountCode (Müşteri Kodu)"],
            false, false, true, false, true, true, false,
            "https://ws.yurticikargo.com:8443/KOPSWebServices/ShippingOrderDispatcherServices", "CONTRACT_VERIFIED"),
        new("ArasKargo", "Aras Kargo", false, "SoapCredentials", ["ApiKey (Kullanıcı Adı)", "ApiSecret (Şifre)", "AccountCode (Müşteri/Sözleşme Kodu)"],
            false, false, true, false, true, true, false,
            "https://customerapi.araskargo.com.tr", "IMPLEMENTED_LIVE_VERIFICATION_REQUIRED"),
        new("KolayGelsin", "Kolay Gelsin", false, "BearerToken", ["ApiKey (API Token)", "AccountCode (Müşteri Kodu)"],
            false, false, true, true, true, true, false,
            "https://api.kolaygelsin.com", "IMPLEMENTED_LIVE_VERIFICATION_REQUIRED"),
    ];

    public static string MapSlugToCarrierCode(string? slugOrName, string? fallbackId)
    {
        var norm = NormalizeToken(slugOrName ?? string.Empty);
        if (norm.Contains("aras")) return "ArasKargo";
        if (norm.Contains("yurtici")) return "YurticiKargo";
        if (norm.Contains("mng") || norm.Contains("dhl")) return "DhlEcommerce";
        if (norm.Contains("surat")) return "SuratKargo";
        if (norm.Contains("ptt")) return "PttKargo";
        if (norm.Contains("hepsijet")) return "HepsiJet";
        if (norm.Contains("ups")) return "UpsKargo";
        if (norm.Contains("kolaygelsin")) return "KolayGelsin";
        if (norm.Contains("navlungo")) return "Navlungo";
        return string.IsNullOrWhiteSpace(slugOrName) ? (fallbackId ?? "Kargonomi") : slugOrName.Trim();
    }

    public static string? BuildTrackingUrl(string? carrierCode, string? trackingNumber)
    {
        if (string.IsNullOrWhiteSpace(trackingNumber)) return null;
        var code = MapSlugToCarrierCode(carrierCode, carrierCode);
        var trk = Uri.EscapeDataString(trackingNumber.Trim());
        return code switch
        {
            "ArasKargo" => $"https://kargotakip.araskargo.com.tr/mainpage.aspx?code={trk}",
            "YurticiKargo" => $"https://www.yurticikargo.com/tr/online-servisler/gonderi-sorgula?code={trk}",
            "DhlEcommerce" => $"https://kargotakip.dhlecommerce.com.tr/?gonderino={trk}",
            "SuratKargo" => $"https://www.suratkargo.com.tr/KargoTakip/?kargotakipno={trk}",
            "PttKargo" => $"https://gonderitakip.ptt.gov.tr/Track/Verify?q={trk}",
            "HepsiJet" => $"https://www.hepsijet.com/gonderi-takibi/{trk}",
            "UpsKargo" => $"https://www.ups.com/track?loc=tr_TR&tracknum={trk}",
            "KolayGelsin" => $"https://esube.kolaygelsin.com/shipments?trackingNumber={trk}",
            "Navlungo" => $"https://www.navlungo.com/tracking?code={trk}",
            _ => $"https://www.kargonomi.com.tr/kargo-takip?code={trk}",
        };
    }
}
