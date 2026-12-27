using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace GIBFramework.Infrastructure.Providers;

public sealed record GibDirectSendDocumentResult(
    SendOutcome Outcome,
    string EnvelopeId,
    string FileName,
    string Md5Hash,
    string? Message,
    string? ResponseHash,
    int? FaultCode,
    string? FaultMessage,
    byte[] RawRequest,
    byte[] RawResponse);

public sealed record GibDirectAppResponseResult(
    bool Found,
    bool IsUnknownState,
    string EnvelopeId,
    string? ResponseCode,
    string? Description,
    ProviderDocumentState MappedState,
    string? RawApplicationResponseXml,
    int? FaultCode,
    string? FaultMessage);

public sealed record GibDirectEArsivSendResult(
    SendOutcome Outcome,
    string FileName,
    string? ReturnMessage,
    int? FaultCode,
    string? FaultMessage,
    byte[] RawRequest,
    byte[] RawResponse);

public sealed record GibDirectEArsivBatchStatusResult(
    string PaketId,
    int DurumKodu,
    string? DurumAciklama,
    string? VergiKimlikNo,
    string? TcKimlikNo,
    bool IsQueuedOrProcessing,
    bool IsFinalSuccess,
    bool IsFailed,
    int? FaultCode,
    string? FaultMessage);

public sealed record GibDirectUserListResult(
    string? FileName,
    byte[] ZipBytes,
    int? FaultCode,
    string? FaultMessage);

/// <summary>
/// Resmî GİB Doğrudan Entegrasyon SOAP 1.2 istemcisi.
/// Sözleşme kaynakları:
/// - e-FaturaPaketi.zip -> EFatura_Test.wsdl / EFatura_Canlı.wsdl (tns: http://gib.gov.tr/vedop3/eFatura)
/// - e-Fatura Uygulaması Ek-3 v1.4 (MTOM, zarf adı/özeti, hata kodları) ve Ek-2 v1.5 (sistem yanıtı durum kodları)
/// - earsiv_paket_v1.21.zip -> EArsivWs.wsdl (tns: http://earsiv.vedop3.ggm.gov.org/)
/// - e-Arşiv Teknik Kılavuzu v1.19 (web servis dönüş/durum kodları, WS-Security)
/// </summary>
public sealed class GibDirectSoapClient(
    IHttpClientFactory httpFactory,
    ProviderOptions options,
    ISigningCertificateProvider? certificates = null,
    IClock? clock = null)
{
    private const int EnvelopeAlreadyExists = 2001;
    private const int EnvelopeNotFound = 2004;
    private const int EFaturaSystemError = 2005;
    private const long EArsivMaxUnzippedBytes = 100L * 1024 * 1024;
    private const int MaxResponseBytes = 32 * 1024 * 1024;

    public const string HttpClientName = "GibDirectSoap";

    public const string EFaturaTestEndpoint = "https://merkeztest.efatura.gov.tr/EFaturaMerkez/services/EFatura";
    public const string EFaturaProdEndpoint = "https://merkez.efatura.gov.tr/EFaturaMerkez/services/EFatura";
    public const string EArsivTestEndpoint  = "https://test.efatura.gov.tr/earsiv/services/EArsivWsPort";

    private static readonly XNamespace Soap12 = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace EFaturaNs = "http://gib.gov.tr/vedop3/eFatura";
    private static readonly XNamespace EArsivNs = "http://earsiv.vedop3.ggm.gov.org/";
    private static readonly XNamespace SbdhNs = "http://www.unece.org/cefact/namespaces/StandardBusinessDocumentHeader";
    private static readonly XNamespace Xop = "http://www.w3.org/2004/08/xop/include";
    private const string MtomRootId = "root@gibframework.local";
    private const string MtomAttachmentId = "document@gibframework.local";
    private static readonly XNamespace EfPkgNs = "http://www.efatura.gov.tr/package-namespace";

    public static string ResolveEFaturaEndpoint(GibPortalEnvironment env, string? overrideUrl = null)
    {
        var defaultUrl = env == GibPortalEnvironment.Production ? EFaturaProdEndpoint : EFaturaTestEndpoint;
        var target = string.IsNullOrWhiteSpace(overrideUrl) ? defaultUrl : overrideUrl.Trim();
        return ValidateOfficialEndpoint(target, env == GibPortalEnvironment.Production
            ? "merkez.efatura.gov.tr"
            : "merkeztest.efatura.gov.tr");
    }

    public static string ResolveEArsivEndpoint(GibPortalEnvironment env, string? overrideUrl = null)
    {
        if (env == GibPortalEnvironment.Test)
        {
            var target = string.IsNullOrWhiteSpace(overrideUrl) ? EArsivTestEndpoint : overrideUrl.Trim();
            return ValidateOfficialEndpoint(target, "test.efatura.gov.tr");
        }

        if (string.IsNullOrWhiteSpace(overrideUrl))
        {
            throw new DomainException("GIB_DIRECT_ENDPOINT_REQUIRED",
                "Canlı GİB e-Arşiv Doğrudan Entegrasyon adresi GİB başvuru onayından sonra profil ayarlarına girilmelidir.");
        }

        return ValidateOfficialGibSuffix(overrideUrl.Trim());
    }

    /// <summary>
    /// İmzalı UBL-TR faturasını GİB Ek-3 StandardBusinessDocument (SBDH) zarfına sarar,
    /// {envelopeId}.xml olarak ZIP'ler ve küçük harf MD5 özetini hesaplar.
    /// İmzalı XML baytları üzerinde hiçbir değişiklik yapılmaz.
    /// </summary>
    public static (string FileName, byte[] ZipBytes, string Md5Hex, byte[] SbdhXmlBytes) PackageSenderEnvelope(
        Guid envelopeId,
        string senderVkn,
        string senderAlias,
        string receiverVkn,
        string receiverAlias,
        byte[] signedUblXml,
        DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(signedUblXml);
        if (signedUblXml.Length == 0)
            throw new ValidationFailedException("XML_EMPTY", "Zarflanacak imzalı UBL-TR içeriği boş olamaz.", []);

        var instanceId = envelopeId.ToString("D").ToLowerInvariant();
        // Ek-1 zarf örneklerinde saat dilimi bulunmaz; değer Türkiye yerel saatidir.
        var creation = createdAtUtc.ToOffset(TimeSpan.FromHours(3)).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

        // İmzalı XML baytlarını canonical yapıyı bozmadan doğrudan göm (XML declaration varsa yalnızca prolog ayıklanır).
        var rawXmlText = Encoding.UTF8.GetString(signedUblXml).TrimStart('\uFEFF').Trim();
        if (rawXmlText.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase))
        {
            var endDecl = rawXmlText.IndexOf("?>", StringComparison.Ordinal);
            if (endDecl >= 0) rawXmlText = rawXmlText[(endDecl + 2)..].TrimStart();
        }

        var sbdh = new StringBuilder(rawXmlText.Length + 1024);
        sbdh.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sbdh.Append($"<sh:StandardBusinessDocument xmlns:sh=\"{SbdhNs.NamespaceName}\" xmlns:ef=\"{EfPkgNs.NamespaceName}\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:schemaLocation=\"{SbdhNs.NamespaceName} PackageProxy_1_2.xsd\">");
        sbdh.Append("<sh:StandardBusinessDocumentHeader>");
        sbdh.Append("<sh:HeaderVersion>1.0</sh:HeaderVersion>");
        sbdh.Append("<sh:Sender>");
        sbdh.Append($"<sh:Identifier>{XmlEscape(senderAlias)}</sh:Identifier>");
        sbdh.Append("<sh:ContactInformation><sh:Contact>");
        sbdh.Append(XmlEscape(senderVkn));
        sbdh.Append("</sh:Contact><sh:ContactTypeIdentifier>VKN_TCKN</sh:ContactTypeIdentifier></sh:ContactInformation>");
        sbdh.Append("</sh:Sender>");
        sbdh.Append("<sh:Receiver>");
        sbdh.Append($"<sh:Identifier>{XmlEscape(receiverAlias)}</sh:Identifier>");
        sbdh.Append("<sh:ContactInformation><sh:Contact>");
        sbdh.Append(XmlEscape(receiverVkn));
        sbdh.Append("</sh:Contact><sh:ContactTypeIdentifier>VKN_TCKN</sh:ContactTypeIdentifier></sh:ContactInformation>");
        sbdh.Append("</sh:Receiver>");
        sbdh.Append("<sh:DocumentIdentification>");
        sbdh.Append("<sh:Standard>UBL-TR</sh:Standard>");
        sbdh.Append("<sh:TypeVersion>1.2</sh:TypeVersion>");
        sbdh.Append($"<sh:InstanceIdentifier>{instanceId}</sh:InstanceIdentifier>");
        sbdh.Append("<sh:Type>SENDERENVELOPE</sh:Type>");
        sbdh.Append($"<sh:CreationDateAndTime>{creation}</sh:CreationDateAndTime>");
        sbdh.Append("</sh:DocumentIdentification>");
        sbdh.Append("</sh:StandardBusinessDocumentHeader>");
        sbdh.Append("<ef:Package><Elements><ElementType>INVOICE</ElementType><ElementCount>1</ElementCount><ElementList>");
        sbdh.Append(rawXmlText);
        sbdh.Append("</ElementList></Elements></ef:Package>");
        sbdh.Append("</sh:StandardBusinessDocument>");

        var sbdhBytes = Encoding.UTF8.GetBytes(sbdh.ToString());
        byte[] zipBytes;
        using (var ms = new MemoryStream())
        {
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = zip.CreateEntry($"{instanceId}.xml", CompressionLevel.Optimal);
                using var es = entry.Open();
                es.Write(sbdhBytes, 0, sbdhBytes.Length);
            }
            zipBytes = ms.ToArray();
        }

        var md5Hex = Convert.ToHexString(MD5.HashData(zipBytes)).ToLowerInvariant();
        return ($"{instanceId}.zip", zipBytes, md5Hex, sbdhBytes);
    }

    public async Task<GibDirectSendDocumentResult> SendDocumentAsync(
        GibPortalEnvironment env,
        string envelopeId,
        string fileName,
        byte[] zipBytes,
        string md5Hex,
        string? endpointOverride,
        CancellationToken ct)
    {
        var endpoint = ResolveEFaturaEndpoint(env, endpointOverride);
        var soap = BuildSoap12Envelope(
            new XElement(EFaturaNs + "documentRequest",
                new XElement("fileName", fileName),
                new XElement("binaryData", new XElement(Xop + "Include", new XAttribute("href", "cid:" + MtomAttachmentId))),
                new XElement("hash", md5Hex)));

        var (reqBytes, respBytes, respDoc) = await PostAsync(endpoint, "sendDocument", Serialize(soap), zipBytes, ct);
        if (TryExtractFault(respDoc, EFaturaNs, "EFaturaFault", "msg", out var fCode, out var fMsg))
        {
            return new GibDirectSendDocumentResult(MapSendFault(fCode), envelopeId, fileName, md5Hex, null, null, fCode, fMsg, reqBytes, respBytes);
        }

        var respEl = respDoc.Descendants(EFaturaNs + "documentResponse").FirstOrDefault()
            ?? throw new DomainException("GIB_DIRECT_CONTRACT_ERROR", "GİB sendDocument yanıtında beklenen documentResponse öğesi bulunamadı.");
        var msg = ChildValue(respEl, "msg");
        var respHash = ChildValue(respEl, "hash");
        // Ek-3: yanıttaki özet gönderilen dosyanınkiyle aynı değilse aktarımın doğru tamamlandığı kabul edilemez.
        var outcome = string.Equals(respHash, md5Hex, StringComparison.OrdinalIgnoreCase) ? SendOutcome.Accepted : SendOutcome.Unknown;
        return new GibDirectSendDocumentResult(outcome, envelopeId, fileName, md5Hex,
            outcome == SendOutcome.Accepted ? msg : "GİB yanıtındaki dosya özeti gönderilen zarfla uyuşmuyor; durum sorgulanmalı.",
            respHash, null, null, reqBytes, respBytes);
    }

    /// <summary>Ek-3 hata kodları: 2001 zarfın GİB'de zaten bulunduğunu, 2005 sistem hatasını bildirir; ikisinde de sonuç yalnız durum sorgusuyla kesinleşir.</summary>
    internal static SendOutcome MapSendFault(int? code) => code switch
    {
        2000 or 2002 or 2003 or EnvelopeNotFound or 2006 or 2007 => SendOutcome.Rejected,
        EnvelopeAlreadyExists or EFaturaSystemError => SendOutcome.Unknown,
        _ => SendOutcome.Unknown,
    };

    public async Task<GibDirectAppResponseResult> GetApplicationResponseAsync(
        GibPortalEnvironment env,
        string envelopeId,
        string? endpointOverride,
        CancellationToken ct)
    {
        var endpoint = ResolveEFaturaEndpoint(env, endpointOverride);
        var soap = BuildSoap12Envelope(
            new XElement(EFaturaNs + "getAppRespRequest",
                new XElement("instanceIdentifier", envelopeId)));

        var (_, _, respDoc) = await PostAsync(endpoint, "getApplicationResponse", Serialize(soap), null, ct);
        if (TryExtractFault(respDoc, EFaturaNs, "EFaturaFault", "msg", out var fCode, out var fMsg))
        {
            var notFound = fCode == EnvelopeNotFound;
            return new GibDirectAppResponseResult(false, !notFound, envelopeId, fCode?.ToString(CultureInfo.InvariantCulture), fMsg,
                notFound ? ProviderDocumentState.NotFound : ProviderDocumentState.Unknown, null, fCode, fMsg);
        }

        var respEl = respDoc.Descendants(EFaturaNs + "getAppRespResponse").FirstOrDefault()
            ?? respDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "getAppRespResponse");
        var appRespXml = respEl is null ? null : ChildValue(respEl, "applicationResponse");
        if (string.IsNullOrWhiteSpace(appRespXml))
        {
            return new GibDirectAppResponseResult(false, true, envelopeId, null, "GİB sistem yanıtı henüz oluşmadı.",
                ProviderDocumentState.Unknown, null, null, null);
        }

        var (code, desc) = ParseSystemApplicationResponse(appRespXml);
        var (mapped, unknown) = MapGibSystemResponseCode(code);
        return new GibDirectAppResponseResult(true, unknown, envelopeId, code, desc, mapped, appRespXml, null, null);
    }

    public async Task<GibDirectEArsivSendResult> SendDocumentFileAsync(
        GibPortalEnvironment env,
        string fileName,
        byte[] reportZipBytes,
        string? endpointOverride,
        CancellationToken ct)
    {
        var endpoint = ResolveEArsivEndpoint(env, endpointOverride);
        ValidateReportPackage(fileName, reportZipBytes);
        var soap = BuildSoap12Envelope(
            new XElement(EArsivNs + "sendDocumentFile",
                new XElement("Attachment",
                    new XElement("fileName", fileName),
                    new XElement("binaryData", Convert.ToBase64String(reportZipBytes)))));

        var (reqBytes, respBytes, respDoc) = await PostAsync(endpoint, "urn:SendDocumentFile", Secure(soap), null, ct);
        if (TryExtractFault(respDoc, EArsivNs, "EArsivFault", "message", out var fCode, out var fMsg))
        {
            return new GibDirectEArsivSendResult(SendOutcome.Unknown, fileName, null, fCode, fMsg, reqBytes, respBytes);
        }

        var respEl = respDoc.Descendants(EArsivNs + "sendDocumentFileResponse").FirstOrDefault()
            ?? throw new DomainException("GIB_DIRECT_CONTRACT_ERROR", "GİB e-Arşiv sendDocumentFile yanıtında beklenen sendDocumentFileResponse öğesi bulunamadı.");
        var ret = ChildValue(respEl, "return");
        return new GibDirectEArsivSendResult(MapEArsivSendReturn(ret), fileName, ret, null, null, reqBytes, respBytes);
    }

    /// <summary>
    /// Teknik Kılavuz v1.19 sendDocumentFile dönüşleri: 000 kaydedildi, 004 paket daha önce gönderilmiş, 001–010 diğer retler.
    /// </summary>
    internal static SendOutcome MapEArsivSendReturn(string? value)
    {
        var code = new string((value ?? string.Empty).Trim().TakeWhile(char.IsAsciiDigit).ToArray());
        return code switch
        {
            "000" => SendOutcome.Accepted,
            "004" => SendOutcome.Unknown,
            "001" or "002" or "003" or "005" or "006" or "007" or "008" or "009" or "010" => SendOutcome.Rejected,
            _ => SendOutcome.Unknown,
        };
    }

    private static void ValidateReportPackage(string fileName, byte[] zipBytes)
    {
        ArgumentNullException.ThrowIfNull(zipBytes);
        if (!fileName.EndsWith(".zip", StringComparison.Ordinal) || !Guid.TryParseExact(fileName[..^4], "D", out _))
        {
            throw new ValidationFailedException("GIB_EARSIV_PACKAGE_INVALID", "e-Arşiv paket adı 36 karakterlik rapor UUID'si ve .zip uzantısından oluşmalıdır.", []);
        }

        try
        {
            using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
            if (zip.Entries.Count != 1 || zip.Entries[0].Length is 0 or > EArsivMaxUnzippedBytes)
            {
                throw new ValidationFailedException("GIB_EARSIV_PACKAGE_INVALID", "e-Arşiv paketi en fazla 100 MB'lık tek bir rapor dosyası içermelidir.", []);
            }
        }
        catch (InvalidDataException)
        {
            throw new ValidationFailedException("GIB_EARSIV_PACKAGE_INVALID", "e-Arşiv paketi geçerli bir ZIP dosyası değil.", []);
        }
    }

    public async Task<GibDirectEArsivBatchStatusResult> GetBatchStatusAsync(
        GibPortalEnvironment env,
        string paketId,
        string? endpointOverride,
        CancellationToken ct)
    {
        var endpoint = ResolveEArsivEndpoint(env, endpointOverride);
        var soap = BuildSoap12Envelope(
            new XElement(EArsivNs + "getBatchStatus",
                new XElement("paketId", paketId)));

        var (_, _, respDoc) = await PostAsync(endpoint, "urn:GetBatchStatus", Secure(soap), null, ct);
        if (TryExtractFault(respDoc, EArsivNs, "EArsivFault", "message", out var fCode, out var fMsg))
        {
            return new GibDirectEArsivBatchStatusResult(paketId, fCode ?? -1, fMsg, null, null,
                IsQueuedOrProcessing: false, IsFinalSuccess: false, IsFailed: false, fCode, fMsg);
        }

        var retEl = respDoc.Descendants(EArsivNs + "getBatchStatusResponse").FirstOrDefault()?.Elements().FirstOrDefault(e => e.Name.LocalName == "return")
            ?? respDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "getBatchStatusResponse")?.Elements().FirstOrDefault(e => e.Name.LocalName == "return");
        if (retEl is null)
        {
            throw new DomainException("GIB_DIRECT_CONTRACT_ERROR", "GİB e-Arşiv getBatchStatus yanıtında 'return' (durum) öğesi bulunamadı.");
        }

        var durumKodu = int.TryParse(ChildValue(retEl, "durumKodu"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dk) ? dk : -1;
        var aciklama = ChildValue(retEl, "durumAciklama");
        var vkn = ChildValue(retEl, "vergiKimlikNo");
        var tckn = ChildValue(retEl, "TCKimlikNo");
        var returnedId = ChildValue(retEl, "paketId") ?? paketId;

        // Teknik Kılavuz v1.19: 10 kuyrukta, 15 işleniyor, 30 başarıyla işlendi, 150–167 hata. Listede olmayan kod
        // başarı ya da hata sayılmaz (üç bayrak da false kalır).
        var queuedOrProcessing = durumKodu is 10 or 15;
        var finalSuccess = durumKodu == 30;
        var failed = durumKodu is >= 150 and <= 167;

        return new GibDirectEArsivBatchStatusResult(returnedId, durumKodu, aciklama, vkn, tckn,
            queuedOrProcessing, finalSuccess, failed, null, null);
    }

    public async Task<GibDirectUserListResult> GetUserListAsync(
        GibPortalEnvironment env,
        string type,
        string? endpointOverride,
        CancellationToken ct)
    {
        var endpoint = ResolveEArsivEndpoint(env, endpointOverride);
        var format = type?.Trim().ToUpperInvariant();
        if (format is not ("XML" or "CSV"))
        {
            throw new ValidationFailedException("GIB_USERLIST_FORMAT", "getUserList yalnızca XML veya CSV liste biçimini kabul eder.", []);
        }

        var soap = BuildSoap12Envelope(new XElement(EArsivNs + "getUserList", new XElement("type", format)));

        var (_, _, respDoc) = await PostAsync(endpoint, "urn:GetUserList", Secure(soap), null, ct);
        if (TryExtractFault(respDoc, EArsivNs, "EArsivFault", "message", out var fCode, out var fMsg))
        {
            return new GibDirectUserListResult(null, [], fCode, fMsg);
        }

        var retEl = respDoc.Descendants(EArsivNs + "getUserListResponse").FirstOrDefault()?.Elements().FirstOrDefault(e => e.Name.LocalName == "return")
            ?? respDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "getUserListResponse")?.Elements().FirstOrDefault(e => e.Name.LocalName == "return");
        var fn = retEl is null ? null : ChildValue(retEl, "fileName");
        var b64 = retEl is null ? null : ChildValue(retEl, "binaryData");
        var bytes = string.IsNullOrWhiteSpace(b64) ? [] : Convert.FromBase64String(b64.Trim());
        return new GibDirectUserListResult(fn, bytes, null, null);
    }

    /// <summary>
    /// GİB e-Fatura Ek-2 sistem yanıtı durum kodlarını eşler.
    /// Sistem zarf teslimi (1300) asla ticari kabul/ret ile karıştırılmaz; bilinmeyen kodlar Unknown olarak ayrılır.
    /// </summary>
    public static (ProviderDocumentState State, bool IsUnknown) MapGibSystemResponseCode(string? responseCode)
    {
        if (string.IsNullOrWhiteSpace(responseCode)) return (ProviderDocumentState.Unknown, true);
        if (!int.TryParse(responseCode.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
            return (ProviderDocumentState.Unknown, true);

        return code switch
        {
            1300 => (ProviderDocumentState.Delivered, false), // Zarf alıcı sistemde başarıyla tamamlandı (ticari kabul değildir)
            1000 or 1100 or 1200 or 1210 or 1220 => (ProviderDocumentState.Sent, false), // Kuyrukta / işleniyor / alıcıya iletim sürüyor
            1163 or 1164 => (ProviderDocumentState.Unknown, false), // Fatura GİB'de zaten kayıtlı: mükerrer, elle mutabakat gerekir
            1110 or 1111 or 1120 or 1130 or 1131 or 1132 or 1133 or 1140 or 1141 or 1142 or 1143 or 1150 or 1160 or 1161 or 1162
                or 1170 or 1171 or 1172 or 1175 or 1176 or 1177 or 1180 or 1181 or 1182 or 1183 or 1190 or 1195
                => (ProviderDocumentState.Rejected, false),
            1215 or 1230 => (ProviderDocumentState.Rejected, false), // Gönderim sonlandı / alıcı sistem yanıtı başarısız
            1235 => (ProviderDocumentState.Cancelled, false), // Fatura iptale konu edildi
            _ => (ProviderDocumentState.Unknown, true), // Bilinmeyen dış kod başarıya, redde veya "bulunamadı"ya çevrilmez
        };
    }

    internal static (string? ResponseCode, string? Description) ParseSystemApplicationResponse(string xml)
    {
        var doc = ParseXmlSafely(xml);
        var code = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "ResponseCode")?.Value?.Trim();
        var desc = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Description")?.Value?.Trim();
        return (code, desc);
    }

    private static string Serialize(XDocument soap) => soap.ToString(SaveOptions.DisableFormatting);

    private string Secure(XDocument soap)
    {
        var certificate = certificates?.GetSigningCertificate()
            ?? throw new DomainException("SIGN_CERT_NOT_CONFIGURED", "e-Arşiv web servisi için mali mühür veya NES sertifikası yapılandırılmamış.");
        return WsSecurity.Sign(Serialize(soap), certificate, clock?.UtcNow ?? DateTimeOffset.UtcNow);
    }

    private async Task<(byte[] ReqBytes, byte[] RespBytes, XDocument RespDoc)> PostAsync(
        string endpointUrl,
        string soapAction,
        string soapXml,
        byte[]? mtomAttachment,
        CancellationToken ct)
    {
        using var client = httpFactory.CreateClient(HttpClientName);
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.RequestTimeoutSeconds, 5, 120));

        using var req = new HttpRequestMessage(HttpMethod.Post, endpointUrl);
        req.Content = mtomAttachment is null ? SoapContent(soapXml, soapAction) : MtomContent(soapXml, soapAction, mtomAttachment);
        var reqBytes = await req.Content.ReadAsByteArrayAsync(ct);

        HttpResponseMessage resp;
        try
        {
            resp = await client.SendAsync(req, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DomainException("PROVIDER_RESULT_AMBIGUOUS", $"GİB çağrısı zaman aşımına uğradı ({soapAction}). Sonuç durum sorgusuyla doğrulanmadan tekrar gönderilmez.");
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
            or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError)
        {
            throw new ProviderUnavailableException($"GİB doğrudan entegrasyon servisine bağlanılamadı ({soapAction}); istek iletilmedi.");
        }
        catch (HttpRequestException)
        {
            throw new DomainException("PROVIDER_RESULT_AMBIGUOUS", $"GİB bağlantısı yanıt alınmadan kesildi ({soapAction}). Sonuç durum sorgusuyla doğrulanmadan tekrar gönderilmez.");
        }

        using (resp)
        {
            var respBytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (respBytes.Length is 0 or > MaxResponseBytes)
            {
                throw new DomainException("GIB_DIRECT_CONTRACT_ERROR", $"GİB servisi boş veya sınırı aşan yanıt döndürdü (HTTP {(int)resp.StatusCode}).");
            }

            XDocument respDoc;
            try
            {
                respDoc = ParseSoapResponse(respBytes, resp.Content.Headers.ContentType);
            }
            catch (XmlException) when (!resp.IsSuccessStatusCode)
            {
                throw new DomainException("GIB_DIRECT_CONTRACT_ERROR", $"GİB servisi SOAP olmayan bir hata yanıtı döndürdü (HTTP {(int)resp.StatusCode}).");
            }

            if (!resp.IsSuccessStatusCode && !respDoc.Descendants(Soap12 + "Fault").Any())
            {
                throw new DomainException("GIB_DIRECT_CONTRACT_ERROR", $"GİB servisi HTTP {(int)resp.StatusCode} döndürdü; SOAP Fault ayrıntısı yok.");
            }

            return (reqBytes, respBytes, respDoc);
        }
    }

    private static ByteArrayContent SoapContent(string soapXml, string soapAction)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(soapXml));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/soap+xml") { CharSet = "utf-8" };
        content.Headers.ContentType.Parameters.Add(new NameValueHeaderValue("action", $"\"{soapAction}\""));
        return content;
    }

    private static MultipartContent MtomContent(string soapXml, string soapAction, byte[] attachment)
    {
        var multipart = new MultipartContent("related", "uuid-" + Guid.NewGuid().ToString("D"));
        var parameters = multipart.Headers.ContentType!.Parameters;
        parameters.Add(new NameValueHeaderValue("type", "\"application/xop+xml\""));
        parameters.Add(new NameValueHeaderValue("start", $"\"<{MtomRootId}>\""));
        parameters.Add(new NameValueHeaderValue("start-info", "\"application/soap+xml\""));
        parameters.Add(new NameValueHeaderValue("action", $"\"{soapAction}\""));

        var root = new ByteArrayContent(Encoding.UTF8.GetBytes(soapXml));
        root.Headers.ContentType = new MediaTypeHeaderValue("application/xop+xml") { CharSet = "UTF-8" };
        root.Headers.ContentType.Parameters.Add(new NameValueHeaderValue("type", "\"application/soap+xml\""));
        root.Headers.Add("Content-Transfer-Encoding", "8bit");
        root.Headers.TryAddWithoutValidation("Content-ID", $"<{MtomRootId}>");
        multipart.Add(root);

        var binary = new ByteArrayContent(attachment);
        binary.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        binary.Headers.Add("Content-Transfer-Encoding", "binary");
        binary.Headers.TryAddWithoutValidation("Content-ID", $"<{MtomAttachmentId}>");
        multipart.Add(binary);
        return multipart;
    }

    /// <summary>Düz SOAP veya MTOM (multipart/related) yanıtı okur; xop:Include öğelerini base64 içerikle değiştirir.</summary>
    internal static XDocument ParseSoapResponse(byte[] body, MediaTypeHeaderValue? contentType)
    {
        if (!string.Equals(contentType?.MediaType, "multipart/related", StringComparison.OrdinalIgnoreCase))
        {
            return ParseXmlSafely(Encoding.UTF8.GetString(body));
        }

        var boundary = contentType!.Parameters.FirstOrDefault(p => string.Equals(p.Name, "boundary", StringComparison.OrdinalIgnoreCase))?.Value?.Trim('"');
        if (string.IsNullOrEmpty(boundary) || boundary.Length > 70)
        {
            throw new DomainException("GIB_DIRECT_CONTRACT_ERROR", "GİB MTOM yanıtında geçerli bir boundary yok.");
        }

        var parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        byte[]? root = null;
        var delimiter = Encoding.ASCII.GetBytes("--" + boundary);
        var headerEnd = "\r\n\r\n"u8;
        var span = body.AsSpan();
        var at = span.IndexOf(delimiter);
        while (at >= 0)
        {
            var part = span[(at + delimiter.Length)..];
            if (part.StartsWith("--"u8)) break;
            var next = part.IndexOf(delimiter);
            var split = part.IndexOf(headerEnd);
            if (next < 0 || split < 0 || split > next)
            {
                throw new DomainException("GIB_DIRECT_CONTRACT_ERROR", "GİB MTOM yanıtı eksik veya bozuk.");
            }

            var headers = Encoding.ASCII.GetString(part[..split]);
            var contentEnd = next >= 2 && part[(next - 2)..next].SequenceEqual("\r\n"u8) ? next - 2 : next;
            var bytes = part[(split + 4)..Math.Max(split + 4, contentEnd)].ToArray();
            root ??= bytes;
            var id = headers.Split("\r\n").FirstOrDefault(h => h.StartsWith("Content-ID:", StringComparison.OrdinalIgnoreCase));
            if (id is not null) parts[id[11..].Trim().Trim('<', '>')] = bytes;
            at += delimiter.Length + next;
        }

        var doc = ParseXmlSafely(Encoding.UTF8.GetString(root ?? throw new DomainException("GIB_DIRECT_CONTRACT_ERROR", "GİB MTOM yanıtında SOAP bölümü yok.")));
        foreach (var include in doc.Descendants(Xop + "Include").ToList())
        {
            var href = (string?)include.Attribute("href") ?? string.Empty;
            var cid = href.StartsWith("cid:", StringComparison.OrdinalIgnoreCase) ? Uri.UnescapeDataString(href[4..]) : string.Empty;
            include.Parent!.Value = parts.TryGetValue(cid, out var data)
                ? Convert.ToBase64String(data)
                : throw new DomainException("GIB_DIRECT_CONTRACT_ERROR", "GİB MTOM yanıtındaki ek bulunamadı.");
        }

        return doc;
    }

    private static XDocument BuildSoap12Envelope(XElement bodyElement) =>
        new(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement(Soap12 + "Envelope",
                new XAttribute(XNamespace.Xmlns + "soap12", Soap12.NamespaceName),
                new XElement(Soap12 + "Header"),
                new XElement(Soap12 + "Body", bodyElement)));

    private static bool TryExtractFault(XDocument doc, XNamespace ns, string detailName, string msgElement, out int? code, out string? message)
    {
        code = null;
        message = null;

        var fault = doc.Descendants(Soap12 + "Fault").FirstOrDefault()
            ?? doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Fault");
        if (fault is null) return false;

        var detail = fault.Descendants(ns + detailName).FirstOrDefault()
            ?? fault.Descendants().FirstOrDefault(e => e.Name.LocalName == detailName);
        if (detail is not null)
        {
            if (int.TryParse(ChildValue(detail, "code"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                code = parsed;
            message = ChildValue(detail, msgElement);
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            message = fault.Descendants().FirstOrDefault(e => e.Name.LocalName is "Text" or "faultstring")?.Value?.Trim()
                ?? "GİB SOAP Fault döndürdü.";
        }

        return true;
    }

    private static XDocument ParseXmlSafely(string xml)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersFromEntities = 0,
            MaxCharactersInDocument = 32 * 1024 * 1024,
        };
        using var sr = new StringReader(xml);
        using var xr = XmlReader.Create(sr, settings);
        return XDocument.Load(xr, LoadOptions.None);
    }

    private static string? ChildValue(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();

    private static string ValidateOfficialEndpoint(string url, string expectedHost)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length != 0
            || !uri.IsDefaultPort || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || !string.Equals(uri.IdnHost, expectedHost, StringComparison.OrdinalIgnoreCase))
        {
            throw new ValidationFailedException("PROVIDER_ENDPOINT_DISALLOWED",
                $"GİB Doğrudan Entegrasyon için yalnızca resmî HTTPS '{expectedHost}' adresi kabul edilir.", []);
        }
        return uri.AbsoluteUri;
    }

    private static string ValidateOfficialGibSuffix(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length != 0
            || !uri.IsDefaultPort || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || (!uri.IdnHost.EndsWith(".efatura.gov.tr", StringComparison.OrdinalIgnoreCase)
                && !uri.IdnHost.EndsWith(".gib.gov.tr", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ValidationFailedException("PROVIDER_ENDPOINT_DISALLOWED",
                "Canlı GİB Doğrudan Entegrasyon adresi yalnızca resmî *.efatura.gov.tr veya *.gib.gov.tr HTTPS hostu olabilir.", []);
        }
        return uri.AbsoluteUri;
    }

    private static string XmlEscape(string value) =>
        System.Security.SecurityElement.Escape(value ?? string.Empty) ?? string.Empty;
}
