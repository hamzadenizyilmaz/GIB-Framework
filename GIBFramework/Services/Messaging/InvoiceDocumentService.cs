using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Hosting;
using GIBFramework.DAL.Messaging;
using GIBFramework.Services.Invoices;

namespace GIBFramework.Services.Messaging;

public sealed class InvoiceDocumentService(
    InvoiceService invoices,
    TenantLogoRepository logos,
    Qr.QrCodeService qr,
    Documents.GibHtmlPdfConverter gibPdf,
    IEvidenceVault vault,
    IDataProtectionProvider dataProtection,
    JwtOptions jwt,
    SecurityOptions security,
    AppOptions app,
    ProviderOptions providers,
    IHostEnvironment host)
{
    internal const string PreviewPolicy = "default-src 'none'; style-src 'unsafe-inline'; img-src data:; font-src data:; form-action 'none'; base-uri 'none'";
    internal const string GatePolicy = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; form-action 'self'; base-uri 'none'";
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromDays(400);
    public static readonly TimeSpan ArchiveLinkLifetime = TimeSpan.FromDays(3700);
    public static readonly TimeSpan UnlockLifetime = TimeSpan.FromHours(24);

    public static bool IsShareable(Invoice invoice) =>
        (invoice.Status is DocumentStatus.Sent or DocumentStatus.Acknowledged or DocumentStatus.Delivered or DocumentStatus.Accepted
            || (invoice.DocumentType == EDocumentType.EArsiv && invoice.Status is DocumentStatus.Cancelled or DocumentStatus.Objected))
        && !string.IsNullOrWhiteSpace(invoice.DocumentNumber)
        && !string.IsNullOrWhiteSpace(invoice.SignedXmlSha256)
        && !string.IsNullOrWhiteSpace(invoice.ProviderReference)
        && !invoice.ProviderReference.StartsWith("SBX-", StringComparison.OrdinalIgnoreCase)
        && (invoice.IssuanceChannel != IssuanceChannel.GibPortal
            || (invoice.PortalEnvironment == GibPortalEnvironment.Production && invoice.PortalEvidenceVerified));

    private bool IsSandboxOrNonProduction =>
        string.Equals(providers.Active, "Sandbox", StringComparison.OrdinalIgnoreCase)
        || !host.IsProduction();

    public bool IsShareableForEnvironment(Invoice invoice)
    {
        if (IsShareable(invoice))
        {
            return true;
        }

        if (!IsSandboxOrNonProduction)
        {
            return false;
        }

        return invoice.Status is DocumentStatus.Approved or DocumentStatus.Signing or DocumentStatus.Signed
            or DocumentStatus.Queued or DocumentStatus.Transmitting or DocumentStatus.InDoubt
            or DocumentStatus.Sent or DocumentStatus.Acknowledged or DocumentStatus.Delivered or DocumentStatus.Accepted
            && (!string.IsNullOrWhiteSpace(invoice.DocumentNumber) || !string.IsNullOrWhiteSpace(invoice.DraftNumber));
    }

    private static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        ["C62"] = "Adet", ["NIU"] = "Adet", ["KGM"] = "Kg", ["GRM"] = "g", ["LTR"] = "Lt", ["MTR"] = "m", ["MTK"] = "m²", ["MTQ"] = "m³",
        ["HUR"] = "Saat", ["DAY"] = "Gün", ["MON"] = "Ay", ["ANN"] = "Yıl", ["PA"] = "Paket", ["BX"] = "Kutu", ["SET"] = "Set", ["KWH"] = "kWh",
    };

    private ITimeLimitedDataProtector Protector => dataProtection.CreateProtector("GIBFramework.InvoiceLink.v1").ToTimeLimitedDataProtector();

    private ITimeLimitedDataProtector UnlockProtector => dataProtection.CreateProtector("GIBFramework.PublicAccess.v1").ToTimeLimitedDataProtector();

    private string ResolveLinkSigningKey() =>
        !string.IsNullOrWhiteSpace(security.InvoiceLinkSigningKey)
            ? security.InvoiceLinkSigningKey
            : "gf-dev-invoice-link|" + jwt.SigningKey;

    public string ResolveAccessCode(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return AccessCode.Normalize(invoice.AccessCode) ?? AccessCode.DeriveLegacy(ResolveLinkSigningKey(), invoice.TenantId, invoice.Id);
    }

    public string BuildUnlockToken(Guid invoiceId, TimeSpan? lifetime = null)
    {
        var bytes = invoiceId.ToByteArray();
        return Base64Url(UnlockProtector.Protect(bytes, DateTimeOffset.UtcNow.Add(lifetime ?? UnlockLifetime)));
    }

    public bool IsUnlocked(Invoice invoice, string? cookieToken, string? headerCode)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (AccessCode.Matches(ResolveAccessCode(invoice), headerCode))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(cookieToken) || cookieToken.Length >= 512)
        {
            return false;
        }

        try
        {
            var bytes = UnlockProtector.Unprotect(FromBase64Url(cookieToken), out _);
            return bytes.Length == 16 && new Guid(bytes) == invoice.Id;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException)
        {
            return false;
        }
    }

    public string PublicLink(Guid tenantId, Guid invoiceId, TimeSpan? lifetime = null) =>
        $"{app.PublicInvoiceBaseUrl}/f/{Token(tenantId, invoiceId, lifetime)}";

    public string PdfLink(Guid tenantId, Guid invoiceId, TimeSpan? lifetime = null, bool directDownload = false) =>
        $"{app.PublicInvoiceBaseUrl}/f/{Token(tenantId, invoiceId, lifetime, directDownload)}/fatura.pdf";

    public string SignedXmlLink(Guid tenantId, Guid invoiceId) =>
        $"{app.PublicInvoiceBaseUrl}/f/{Token(tenantId, invoiceId, directDownload: true)}/xml";

    public string PanelLink(Guid invoiceId) => $"{app.BaseUrl}/#/invoices/{invoiceId}";

    public string Token(Guid tenantId, Guid invoiceId, TimeSpan? lifetime = null, bool directDownload = false)
    {
        if (lifetime is { } duration)
        {
            return TimedToken(tenantId, invoiceId, DateTimeOffset.UtcNow.Add(duration), directDownload);
        }

        var payload = new byte[20];
        payload[0] = directDownload ? (byte)0x11 : (byte)0x10;
        var rawId = invoiceId.ToByteArray();
        var tag = ComputeShortTag(payload[0], rawId);
        var mask = ComputeShortMask(payload[0], tag);
        for (var i = 0; i < 16; i++)
        {
            payload[1 + i] = (byte)(rawId[i] ^ mask[i]);
        }

        Buffer.BlockCopy(tag, 0, payload, 17, 3);
        return Base64Url(payload);
    }

    public (Guid TenantId, Guid InvoiceId, bool DirectDownload)? ReadToken(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length is < 20 or >= 1000 || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            return null;

        try
        {
            var raw = FromBase64Url(token);
            if (raw.Length == 20 && raw[0] is 0x10 or 0x11)
            {
                var tag = raw.AsSpan(17, 3);
                var mask = ComputeShortMask(raw[0], tag);
                var idBytes = new byte[16];
                for (var i = 0; i < 16; i++)
                {
                    idBytes[i] = (byte)(raw[1 + i] ^ mask[i]);
                }

                var expected = ComputeShortTag(raw[0], idBytes);
                if (CryptographicOperations.FixedTimeEquals(tag, expected))
                {
                    return (Guid.Empty, new Guid(idBytes), raw[0] == 0x11);
                }

                return null;
            }

            if (raw.Length == TimedTokenLength && raw[0] is TimedView or TimedDownload)
            {
                return ReadTimedToken(raw);
            }

            var bytes = Protector.Unprotect(raw, out _);
            return bytes.Length switch
            {
                32 => (new Guid(bytes.AsSpan(0, 16)), new Guid(bytes.AsSpan(16, 16)), false),
                33 => (new Guid(bytes.AsSpan(0, 16)), new Guid(bytes.AsSpan(16, 16)), bytes[32] == 1),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }

    // Süreli bağlantı: tür (1), maskeli [firma (16), fatura (16), bitiş saniyesi (4)], HMAC etiketi (16).
    private const byte TimedView = 0x20;
    private const byte TimedDownload = 0x21;
    private const int TimedBodyLength = 36;
    private const int TimedTokenLength = 1 + TimedBodyLength + 16;

    internal string TimedToken(Guid tenantId, Guid invoiceId, DateTimeOffset expiresAt, bool directDownload)
    {
        var raw = new byte[TimedTokenLength];
        raw[0] = directDownload ? TimedDownload : TimedView;
        var body = raw.AsSpan(1, TimedBodyLength);
        tenantId.TryWriteBytes(body);
        invoiceId.TryWriteBytes(body[16..]);
        BinaryPrimitives.WriteUInt32BigEndian(body[32..], checked((uint)expiresAt.ToUnixTimeSeconds()));
        var tag = TimedTag(raw.AsSpan(0, 1 + TimedBodyLength));
        tag.CopyTo(raw, 1 + TimedBodyLength);
        ApplyTimedMask(body, tag);
        return Base64Url(raw);
    }

    private (Guid TenantId, Guid InvoiceId, bool DirectDownload)? ReadTimedToken(byte[] raw)
    {
        var body = raw.AsSpan(1, TimedBodyLength);
        var tag = raw.AsSpan(1 + TimedBodyLength).ToArray();
        ApplyTimedMask(body, tag);
        if (!CryptographicOperations.FixedTimeEquals(tag, TimedTag(raw.AsSpan(0, 1 + TimedBodyLength)))
            || DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= BinaryPrimitives.ReadUInt32BigEndian(body[32..]))
        {
            return null;
        }

        return (new Guid(body[..16]), new Guid(body[16..32]), raw[0] == TimedDownload);
    }

    private byte[] TimedTag(ReadOnlySpan<byte> content) =>
        HMACSHA256.HashData(Encoding.UTF8.GetBytes("gf-timed-inv-v1|" + ResolveLinkSigningKey()), content)[..16];

    private void ApplyTimedMask(Span<byte> body, byte[] tag)
    {
        var mask = HKDF.Expand(HashAlgorithmName.SHA256, SHA256.HashData(Encoding.UTF8.GetBytes("gf-timed-mask-v1|" + ResolveLinkSigningKey())), body.Length, tag);
        for (var i = 0; i < body.Length; i++)
        {
            body[i] ^= mask[i];
        }
    }

    private byte[] ComputeShortTag(byte flags, byte[] rawInvoiceId)
    {
        var data = new byte[1 + rawInvoiceId.Length];
        data[0] = flags;
        Buffer.BlockCopy(rawInvoiceId, 0, data, 1, rawInvoiceId.Length);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("gf-short-inv-v2|" + ResolveLinkSigningKey()));
        return hmac.ComputeHash(data)[..3];
    }

    private byte[] ComputeShortMask(byte flags, ReadOnlySpan<byte> tag)
    {
        var seed = new byte[1 + tag.Length];
        seed[0] = flags;
        tag.CopyTo(seed.AsSpan(1));
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("gf-short-mask-v2|" + ResolveLinkSigningKey()));
        return hmac.ComputeHash(seed);
    }

    public async Task<Invoice?> LoadAsync(Guid tenantId, Guid invoiceId, CancellationToken ct) =>
        tenantId == Guid.Empty ? await invoices.FindByIdSystemAsync(invoiceId, ct) : await invoices.FindAsync(tenantId, invoiceId, ct);

    public Task<byte[]?> SignedXmlAsync(Invoice invoice, CancellationToken ct) => invoices.TryGetSignedXmlAsync(invoice, ct);

    public async Task<byte[]> BestXmlAsync(Invoice invoice, CancellationToken ct) =>
        (await invoices.GetBestXmlAsync(invoice, ct)).Bytes;

    public async Task<bool> HasShareableEvidenceAsync(Invoice invoice, CancellationToken ct) =>
        IsShareableForEnvironment(invoice)
        && (IsSandboxOrNonProduction || await SignedXmlAsync(invoice, ct) is { Length: > 0 });

    public static string FileBaseName(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return invoice.DocumentNumber ?? invoice.DraftNumber ?? invoice.Id.ToString("N");
    }

    public static string DocumentTypeLabel(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return invoice.DocumentType == EDocumentType.EFatura ? "e-Fatura" : "e-Arşiv Fatura";
    }

    public async Task<byte[]> RenderPdfAsync(Invoice invoice, CancellationToken ct, string? liveGibHtml = null) =>
        (await RenderPdfWithSourceAsync(invoice, ct, liveGibHtml)).Bytes;

    public async Task<(byte[] Bytes, bool IsOfficialGib)> RenderPdfWithSourceAsync(Invoice invoice, CancellationToken ct, string? liveGibHtml = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var gibHtml = !string.IsNullOrWhiteSpace(liveGibHtml)
            ? liveGibHtml
            : await TryGetOriginalHtmlAsync(invoice, ct);
        if (!string.IsNullOrWhiteSpace(gibHtml))
        {
            var converted = await gibPdf.TryConvertAsync(gibHtml, ct);
            if (converted is { Length: > 0 })
            {
                return (converted, true);
            }
        }

        if (gibPdf.IsAvailable)
        {
            var styledHtml = await RenderHtmlAsync(invoice, publicView: false, token: null, ct);
            var styledPdf = await gibPdf.TryConvertAsync(styledHtml, ct);
            if (styledPdf is { Length: > 0 })
            {
                return (styledPdf, false);
            }
        }

        var logo = await logos.GetAsync(invoice.TenantId, ct);
        var modules = invoice.SignedXmlSha256 is null ? null : qr.Modules(qr.BuildPayload(invoice));
        var localPdf = Documents.PdfInvoiceRenderer.Render(invoice, logo is null ? null : new Documents.PdfLogo(logo.ContentType, logo.Data), modules,
            DocumentTypeLabel(invoice), FileBaseName(invoice));
        return (localPdf, false);
    }

    public static string Money(decimal value, string currency) =>
        value.ToString("N2", Tr) + (currency == "TRY" ? " TL" : " " + currency);

    public async Task<string> RenderHtmlAsync(Invoice invoice, bool publicView, string? token, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var logo = await logos.GetAsync(invoice.TenantId, ct);
        var qr = await invoices.TryGetQrPngAsync(invoice, ct);
        var s = invoice.Supplier;
        var c = invoice.Customer;
        var cur = invoice.Currency;
        static string E(string? v) => WebUtility.HtmlEncode(v ?? string.Empty);
        string M(decimal v) => E(Money(v, cur));

        var sb = new StringBuilder();
        sb.Append("<!doctype html><html lang=\"tr\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append("<meta name=\"robots\" content=\"noindex,nofollow\">");
        sb.Append("<title>").Append(E($"{DocumentTypeLabel(invoice)} {FileBaseName(invoice)}")).Append("</title><style>");
        sb.Append("""
            *{box-sizing:border-box}body{margin:0;background:#eef1f4;font-family:Arial,Helvetica,sans-serif;color:#111;font-size:11.5px;line-height:1.4}
            .page{max-width:900px;margin:18px auto;background:#fff;border:1px solid #d5dbe3;box-shadow:0 4px 20px rgba(15,40,80,.07);padding:26px 32px}
            .bar{display:flex;justify-content:space-between;gap:12px;align-items:center;max-width:900px;margin:14px auto 0;padding:0 8px}
            .bar a{display:inline-block;background:#0778e6;color:#fff;text-decoration:none;padding:8px 16px;border-radius:20px;font-weight:600;font-size:12.5px}
            .bar span{color:#4a5568;font-size:12px}
            .top-grid{display:grid;grid-template-columns:minmax(0,1.35fr) minmax(0,.8fr) minmax(0,1.15fr);gap:18px;align-items:start}
            .logo-wrap{margin-bottom:8px;min-height:10px}.logo{max-height:66px;max-width:230px;object-fit:contain;display:block}
            .party-box{border-top:2px solid #111;border-bottom:2px solid #111;padding:7px 0;font-size:11px;overflow-wrap:anywhere}
            .party-title{font-weight:700;font-size:12px;margin-bottom:3px;text-transform:uppercase}
            .buyer-box{border-bottom:2px solid #111;padding:8px 0;margin-top:8px;font-size:11px;overflow-wrap:anywhere}
            .buyer-box .sayin{font-weight:700;font-size:11.5px;margin-bottom:2px}
            .ettn-line{margin-top:8px;font-size:11.5px;overflow-wrap:anywhere}.mono{font-family:Consolas,monospace}
            .center-col{text-align:center;padding-top:16px}.emblem{width:76px;height:76px;display:inline-block}
            .center-col h1{margin:8px 0 3px;font-size:16px;font-weight:700;color:#111}
            .center-col .draft-pill{display:inline-block;margin-top:4px;padding:2px 8px;border:1px solid #d97706;color:#92400e;background:#fef3c7;border-radius:4px;font-size:10.5px;font-weight:600}
            .right-col{display:flex;flex-direction:column;align-items:flex-end;gap:12px}
            .qr-slot{text-align:right;min-height:96px}.qr{width:110px;height:110px;image-rendering:pixelated;border:1px solid #e2e8f0}
            table.meta{width:100%;border-collapse:collapse;font-size:11px}
            table.meta td{border:1px solid #222;padding:3px 6px;vertical-align:top;overflow-wrap:anywhere}
            table.meta td:first-child{font-weight:700;width:46%;background:#f9fafb}
            .line-scroll{overflow:auto;margin-top:14px}
            table.lines{width:100%;border-collapse:collapse;font-size:11px}
            table.lines th{background:#f3f4f6;text-align:center;font-weight:700;font-size:11px;color:#111;padding:6px 5px;border:1px solid #222}
            table.lines td{padding:5px 6px;border:1px solid #222;vertical-align:top}
            .num{text-align:right;white-space:nowrap;font-variant-numeric:tabular-nums}
            .muted{color:#4b5563}
            .totals{display:flex;justify-content:space-between;gap:20px;margin-top:10px;align-items:flex-start}
            .totals table{border-collapse:collapse;min-width:340px;font-size:11px;margin-left:auto}
            .totals td{padding:4px 7px;border:1px solid #222}.totals td:first-child{font-weight:700;text-align:right}
            .totals td.num{min-width:95px}.totals tr.grand td{font-weight:700;background:#f9fafb}
            .notes{margin-top:12px;border:1px solid #222;padding:8px 10px;font-size:11.5px;line-height:1.5}
            .legal-blue{color:#0026ff;font-weight:700;margin-top:2px}
            .extra-table{margin-top:8px;width:100%;border-collapse:collapse;table-layout:fixed;font-size:10.5px}
            .extra-table caption{text-align:left;font-weight:700;border:1px solid #222;border-bottom:0;padding:3px 6px;background:#f9fafb}
            .extra-table th,.extra-table td{border:1px solid #222;padding:4px 5px;height:22px;overflow-wrap:anywhere;text-align:center}
            .extra-table th{font-weight:700;background:#f9fafb}
            .foot{margin-top:14px;font-size:10.5px;color:#64748b;display:flex;justify-content:space-between;gap:12px;flex-wrap:wrap}
            @media (max-width:680px){.page{padding:16px 12px;margin:0;border:0}.top-grid{grid-template-columns:1fr}.right-col{align-items:stretch}.totals{flex-direction:column}.totals table{min-width:0;width:100%}}
            @media print{body{background:#fff}.bar{display:none}.page{box-shadow:none;border:0;margin:0;max-width:none;padding:12px}}
            """);
        sb.Append("</style></head><body>");
        if (publicView && token is not null)
        {
            var encodedToken = E(token);
            sb.Append("<div class=\"bar\"><span>").Append(E(s.Title)).Append("</span><span>")
              .Append("<a href=\"/f/").Append(encodedToken).Append("/fatura.pdf\">PDF indir</a> ")
              .Append("<a href=\"/f/").Append(encodedToken).Append("/fatura.html\">HTML indir</a> ")
              .Append("<a href=\"/f/").Append(encodedToken).Append("/xml\">UBL-TR XML indir</a>")
              .Append("</span></div>");
        }

        sb.Append("<div class=\"page\"><div class=\"top-grid\"><div>");
        if (logo is not null)
        {
            sb.Append("<div class=\"logo-wrap\"><img class=\"logo\" alt=\"").Append(E(s.Title)).Append("\" src=\"data:").Append(E(logo.ContentType)).Append(";base64,")
                .Append(Convert.ToBase64String(logo.Data)).Append("\"></div>");
        }

        sb.Append("<div class=\"party-box\"><div class=\"party-title\">").Append(E(s.Title)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(s.FullAddress))
            sb.Append("<div>").Append(E(s.FullAddress)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(s.Phone) || !string.IsNullOrWhiteSpace(s.Fax))
        {
            var contact = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(s.Phone)) contact.Add("Tel: " + s.Phone);
            if (!string.IsNullOrWhiteSpace(s.Fax)) contact.Add("Faks: " + s.Fax);
            sb.Append("<div>").Append(E(string.Join(" ", contact))).Append("</div>");
        }
        if (!string.IsNullOrWhiteSpace(s.Website))
            sb.Append("<div>Web Sitesi: ").Append(E(s.Website)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(s.Email))
            sb.Append("<div><!--email_off-->E-Posta: ").Append(E(s.Email)).Append("<!--/email_off--></div>");
        if (!string.IsNullOrWhiteSpace(s.TaxOffice))
            sb.Append("<div>Vergi Dairesi: ").Append(E(s.TaxOffice)).Append("</div>");
        sb.Append("<div>").Append(s.TaxId.Length == 10 ? "VKN" : "TCKN").Append(": ").Append(E(s.TaxId)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(s.TradeRegistryNumber))
            sb.Append("<div>Ticaret Sicil No: ").Append(E(s.TradeRegistryNumber)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(s.MersisNumber))
            sb.Append("<div>MERSİS No: ").Append(E(s.MersisNumber)).Append("</div>");
        sb.Append("</div>");

        sb.Append("<div class=\"buyer-box\"><div class=\"sayin\">SAYIN</div><div style=\"font-weight:700\">").Append(E(c.Title)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(c.FullAddress))
            sb.Append("<div>").Append(E(c.FullAddress)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(c.Email))
            sb.Append("<div><!--email_off-->E-Posta: ").Append(E(c.Email)).Append("<!--/email_off--></div>");
        sb.Append("<div>").Append(c.TaxId.Length == 10 ? "VKN" : "TCKN").Append(": ").Append(E(c.TaxId));
        if (!string.IsNullOrWhiteSpace(c.TaxOffice))
            sb.Append(" · Vergi Dairesi: ").Append(E(c.TaxOffice));
        sb.Append("</div></div>");
        var ettn = Ettn.StatusOf(invoice);
        sb.Append("<div class=\"ettn-line\"><strong>ETTN:</strong> ");
        if (Ettn.IsKnownToGib(ettn))
            sb.Append("<span class=\"mono\">").Append(invoice.Uuid).Append("</span> ");
        if (ettn != EttnStatus.Verified)
            sb.Append("<span class=\"muted\">").Append(E(Ettn.Label(ettn))).Append("</span>");
        sb.Append("</div>");
        sb.Append("</div>");

        var badgeText = invoice.DocumentType == EDocumentType.EFatura ? "e-Fatura" : "E-Arşiv Fatura";
        sb.Append("<div class=\"center-col\">")
          .Append("<svg class=\"emblem\" viewBox=\"0 0 100 100\" role=\"img\" aria-label=\"").Append(E(badgeText)).Append("\">")
          .Append("<circle cx=\"50\" cy=\"50\" r=\"46\" fill=\"#f8fafc\" stroke=\"#1e3a8a\" stroke-width=\"3\"/>")
          .Append("<circle cx=\"50\" cy=\"50\" r=\"35\" fill=\"none\" stroke=\"#dc2626\" stroke-width=\"2\"/>")
          .Append("<text x=\"50\" y=\"57\" text-anchor=\"middle\" font-family=\"Arial,sans-serif\" font-size=\"28\" font-weight=\"700\" fill=\"#dc2626\">GİB</text>")
          .Append("</svg>")
          .Append("<h1>").Append(E(badgeText)).Append("</h1>");
        if (ettn != EttnStatus.Verified)
            sb.Append("<div class=\"draft-pill\">").Append(E(Ettn.Label(ettn))).Append("</div>");
        sb.Append("</div>");

        sb.Append("<div class=\"right-col\"><div class=\"qr-slot\">");
        if (qr is not null)
        {
            sb.Append("<img class=\"qr\" alt=\"Karekod\" src=\"data:image/png;base64,").Append(Convert.ToBase64String(qr)).Append("\">");
        }

        sb.Append("</div><table class=\"meta\">");
        void Row(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                sb.Append("<tr><td>").Append(E(label)).Append("</td><td>").Append(E(value)).Append("</td></tr>");
            }
        }

        Row("Özelleştirme No:", Ubl.UblInvoiceWriter.CustomizationId);
        Row("Senaryo:", invoice.Profile.ToString());
        Row("Fatura Tipi:", invoice.TypeCode.ToString());
        Row(invoice.DocumentNumber is null ? "Taslak No:" : "Fatura No:", FileBaseName(invoice));
        Row("Düzenleme Tarihi:", invoice.IssueDate.ToString("dd-MM-yyyy", Tr));
        Row("Düzenleme Zamanı:", invoice.IssueTime.ToString("HH:mm:ss", Tr));
        Row("Sipariş No:", invoice.OrderNumber);
        Row("İrsaliye No:", invoice.DespatchNumber);
        if (!string.Equals(cur, "TRY", StringComparison.OrdinalIgnoreCase) || invoice.ExchangeRate is not null)
            Row("Para Birimi:", cur + (invoice.ExchangeRate is { } rate ? $" (kur {rate.ToString("N4", Tr)})" : string.Empty));
        sb.Append("</table></div></div>");

        sb.Append("<div class=\"line-scroll\"><table class=\"lines\"><thead><tr><th>Sıra No</th><th>Ürün Kodu</th><th>Malzeme / Hizmet Açıklaması</th><th>Miktar</th><th>Birim Fiyat</th><th>İskonto</th><th>KDV Oranı</th><th>KDV Tutarı</th><th>Mal Hizmet Tutarı</th></tr></thead><tbody>");
        foreach (var l in invoice.Lines.OrderBy(l => l.LineNo))
        {
            sb.Append("<tr><td class=\"num\" style=\"text-align:center\">").Append(l.LineNo).Append("</td><td>").Append(E(l.ProductCode)).Append("</td><td><strong>").Append(E(l.Name)).Append("</strong>");
            if (!string.IsNullOrWhiteSpace(l.Description))
            {
                sb.Append("<div class=\"muted\">").Append(E(l.Description)).Append("</div>");
            }

            sb.Append("</td><td class=\"num\">").Append(E(l.Quantity.ToString("0.####", Tr))).Append(' ').Append(E(Units.TryGetValue(l.UnitCode, out var u) ? u : l.UnitCode))
                .Append("</td><td class=\"num\">").Append(E(l.UnitPrice.ToString("0.00##########################", Tr) + (cur == "TRY" ? " TL" : " " + cur)))
                .Append("</td><td class=\"num\">").Append(l.DiscountAmount > 0 ? M(l.DiscountAmount) : "–")
                .Append("</td><td class=\"num\">%").Append(E(l.VatRate.ToString("0.##", Tr))).Append("</td><td class=\"num\">").Append(M(l.VatAmount))
                .Append("</td><td class=\"num\"><strong>").Append(M(l.LineExtensionAmount)).Append("</strong></td></tr>");
        }

        sb.Append("</tbody></table></div><div class=\"totals\"><div class=\"muted\">");
        if (invoice.Lines.Count > 0)
        {
            sb.Append(invoice.Lines.Count).Append(" kalem");
        }

        sb.Append("</div><table>");
        var t = invoice.Totals;
        sb.Append("<tr><td>Mal Hizmet Toplam Tutarı</td><td class=\"num\">").Append(M(t.LineExtensionAmount + t.AllowanceTotalAmount)).Append("</td></tr>");
        if (t.AllowanceTotalAmount > 0)
        {
            sb.Append("<tr><td>Toplam İskonto</td><td class=\"num\">−").Append(M(t.AllowanceTotalAmount)).Append("</td></tr>");
        }

        sb.Append("<tr><td>Vergi Hariç Tutar</td><td class=\"num\">").Append(M(t.TaxExclusiveAmount)).Append("</td></tr>");
        foreach (var v in t.VatSubtotals)
        {
            sb.Append("<tr><td>Hesaplanan KDV Matrahı (%").Append(E(v.Percent.ToString("0.##", Tr))).Append(")</td><td class=\"num\">").Append(M(v.TaxableAmount)).Append("</td></tr>");
            sb.Append("<tr><td>Hesaplanan ").Append(E(v.TaxName)).Append(" (%").Append(E(v.Percent.ToString("0.##", Tr))).Append(")</td><td class=\"num\">").Append(M(v.TaxAmount)).Append("</td></tr>");
        }

        if (t.WithholdingTotal > 0)
        {
            sb.Append("<tr><td>Tevkifat</td><td class=\"num\">−").Append(M(t.WithholdingTotal)).Append("</td></tr>");
        }

        sb.Append("<tr><td>Vergiler Dahil Toplam Tutarı</td><td class=\"num\">").Append(M(t.TaxInclusiveAmount)).Append("</td></tr>");
        sb.Append("<tr class=\"grand\"><td>Ödenecek Tutar</td><td class=\"num\">").Append(M(t.PayableAmount)).Append("</td></tr></table></div>");

        var words = Documents.InvoicePrintDetails.TryAmountInWords(invoice);
        var printableNotes = invoice.DocumentNotes.Where(note => !Documents.InvoicePrintDetails.IsBankNote(note)).ToArray();
        var isEArsiv = invoice.DocumentType == EDocumentType.EArsiv;
        var isDespatchSub = Documents.InvoicePrintDetails.IsDespatchSubstitute(invoice);
        if (printableNotes.Length > 0 || words is not null || isEArsiv)
        {
            sb.Append("<div class=\"notes\">");
            if (words is not null) sb.Append("<div><strong>Yalnız:</strong> ").Append(E(words)).Append("</div>");
            if (!string.IsNullOrWhiteSpace(s.MersisNumber))
                sb.Append("<div>Ticaret Sicil / Mersis No: ").Append(E(s.MersisNumber)).Append("</div>");
            foreach (var n in printableNotes)
            {
                sb.Append("<div><!--email_off-->").Append(E(n)).Append("<!--/email_off--></div>");
            }
            if (isEArsiv)
            {
                sb.Append("<div class=\"legal-blue\">e-Arşiv izni kapsamında elektronik ortamda iletilmiştir.</div>");
                if (isDespatchSub)
                    sb.Append("<div class=\"legal-blue\">İrsaliye yerine geçer.</div>");
            }
            sb.Append("</div>");
        }

        var bankRows = Documents.InvoicePrintDetails.BankRows(invoice);
        var hasReturns = Documents.InvoicePrintDetails.HasReturnSection(invoice);
        if (bankRows.Count > 0 || hasReturns)
        {
            sb.Append("<table class=\"extra-table\"><thead><tr>");
            foreach (var label in Documents.InvoicePrintDetails.BankColumns)
                sb.Append("<th scope=\"col\">").Append(E(label)).Append("</th>");
            sb.Append("</tr></thead><tbody>");
            if (bankRows.Count == 0) sb.Append("<tr><td></td><td></td><td></td><td></td></tr>");
            foreach (var bank in bankRows)
            {
                sb.Append("<tr>");
                foreach (var field in bank) sb.Append("<td>").Append(E(field)).Append("</td>");
                sb.Append("</tr>");
            }
            sb.Append("</tbody></table>");
        }

        if (hasReturns)
        {
            sb.Append("<table class=\"extra-table\"><caption>İADE ALANI</caption><thead><tr>");
            foreach (var label in Documents.InvoicePrintDetails.ReturnColumns)
                sb.Append("<th scope=\"col\">").Append(E(label)).Append("</th>");
            sb.Append("</tr></thead><tbody>");
            for (var row = 0; row < 5; row++)
            {
                sb.Append("<tr>");
                foreach (var _ in Documents.InvoicePrintDetails.ReturnColumns) sb.Append("<td></td>");
                sb.Append("</tr>");
            }
            sb.Append("</tbody></table>");
        }

        sb.Append("<div class=\"foot\"><span>").Append(E(s.Title)).Append("</span><span>")
          .Append(E("ETTN: " + Ettn.Display(invoice.Uuid, ettn)))
          .Append("</span></div></div></body></html>");
        return sb.ToString();
    }

    public async Task<string?> TryGetOriginalHtmlAsync(Invoice invoice, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var manifests = await vault.ListAsync(invoice.TenantId, invoice.Id, ct);
        var target = manifests.LastOrDefault(m => m.Stage == "signed" && m.Artifacts.Any(a => a.Name == "invoice.html"))
            ?? manifests.LastOrDefault(m => m.Artifacts.Any(a => a.Name == "invoice.html"));
        var artifact = target?.Artifacts.FirstOrDefault(a => a.Name == "invoice.html");
        if (target is not null && artifact is not null
            && await vault.ReadAsync(invoice.TenantId, invoice.Id, target.Sequence, artifact.Name, ct) is { } html
            && Hashing.Sha256Hex(html) == artifact.Sha256)
        {
            return DecodeProviderHtml(html);
        }

        return null;
    }

    public async Task<string> RenderDeliveryHtmlAsync(Invoice invoice, bool publicView, string? token, CancellationToken ct)
    {
        if (await TryGetOriginalHtmlAsync(invoice, ct) is { } original)
        {
            if (!publicView || string.IsNullOrEmpty(token))
            {
                return original;
            }

            return InjectPublicDownloadBar(original, invoice.Supplier.Title, token);
        }

        return await RenderHtmlAsync(invoice, publicView, token, ct);
    }

    public async Task<string> RenderPreviewAsync(Invoice invoice, CancellationToken ct)
    {
        if (await TryGetOriginalHtmlAsync(invoice, ct) is { } original)
        {
            return RestrictPreview(original);
        }

        return await RenderHtmlAsync(invoice, false, null, ct);
    }

    private static string InjectPublicDownloadBar(string html, string supplierTitle, string token)
    {
        var t = WebUtility.HtmlEncode(token);
        var title = WebUtility.HtmlEncode(supplierTitle);
        var bar = "<div style=\"display:flex;justify-content:space-between;align-items:center;gap:10px;flex-wrap:wrap;padding:10px 14px;background:#f8fafc;border-bottom:1px solid #d5dbe3;font-family:Arial,sans-serif;font-size:12.5px\">"
            + $"<span style=\"font-weight:700;color:#111\">{title}</span>"
            + "<span style=\"display:flex;gap:8px;flex-wrap:wrap\">"
            + $"<a href=\"/f/{t}/fatura.pdf\" style=\"background:#0778e6;color:#fff;text-decoration:none;padding:6px 12px;border-radius:16px;font-weight:600\">PDF indir</a>"
            + $"<a href=\"/f/{t}/fatura.html\" style=\"background:#1c3934;color:#fff;text-decoration:none;padding:6px 12px;border-radius:16px;font-weight:600\">HTML indir</a>"
            + $"<a href=\"/f/{t}/xml\" style=\"background:#334155;color:#fff;text-decoration:none;padding:6px 12px;border-radius:16px;font-weight:600\">UBL-TR XML indir</a>"
            + "</span></div>";

        var bodyIdx = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        if (bodyIdx >= 0)
        {
            var bodyEnd = html.IndexOf('>', bodyIdx);
            if (bodyEnd >= 0)
            {
                return html.Insert(bodyEnd + 1, bar);
            }
        }

        return bar + html;
    }

    internal static string RestrictPreview(string html) =>
        $"""<meta http-equiv="Content-Security-Policy" content="{PreviewPolicy}">""" + html;

    public static string RenderCodeGateHtml(Invoice invoice, string actionPath, string? error)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        static string E(string? v) => WebUtility.HtmlEncode(v ?? string.Empty);
        var docNo = FileBaseName(invoice);
        var errorHtml = string.IsNullOrWhiteSpace(error)
            ? string.Empty
            : $"<div class=\"err\" role=\"alert\">{E(error)}</div>";
        return $$"""
            <!doctype html>
            <html lang="tr">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <meta name="robots" content="noindex,nofollow">
            <title>Fatura Erişim Doğrulaması · {{E(docNo)}}</title>
            <style>
            *{box-sizing:border-box}
            body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;padding:20px;background:#faf7f1;font-family:'Segoe UI',Arial,Helvetica,sans-serif;color:#181a2f}
            .card{width:100%;max-width:440px;background:#fffdfa;border:1px solid #e6d8ca;border-radius:14px;box-shadow:0 6px 24px rgba(123,104,84,.08);padding:32px}
            .issuer{font-size:13px;font-weight:700;text-transform:uppercase;letter-spacing:.05em;color:#1c3934;margin-bottom:6px}
            h1{margin:0 0 8px;font-size:21px;line-height:1.3}
            .meta{font-family:Consolas,monospace;font-size:13px;color:#665b59;background:#f2ebe2;display:inline-block;padding:4px 10px;border-radius:6px;margin-bottom:14px}
            p{margin:0 0 18px;font-size:14px;line-height:1.55;color:#665b59}
            label{display:block;font-size:13px;font-weight:600;margin-bottom:6px}
            input{width:100%;padding:12px 14px;border:1px solid #cdb5a3;border-radius:10px;background:#fff;font-family:Consolas,monospace;font-size:19px;font-weight:700;letter-spacing:.12em;text-align:center;text-transform:uppercase;color:#181a2f}
            input:focus{outline:2px solid #22665b;border-color:#22665b}
            button{margin-top:14px;width:100%;padding:12px 18px;border:0;border-radius:10px;background:#1c3934;color:#fff;font-size:15px;font-weight:600;cursor:pointer}
            button:hover{background:#132b27}
            .err{margin-bottom:14px;padding:11px 13px;border-radius:10px;border:1px solid #efcfb3;background:#faebdf;color:#74390e;font-size:13px;font-weight:600}
            .hint{margin-top:16px;font-size:12px;color:#665b59;text-align:center}
            </style>
            </head>
            <body>
            <main class="card">
              <div class="issuer">{{E(invoice.Supplier.Title)}}</div>
              <h1>Fatura görüntüleme doğrulaması</h1>
              <div class="meta">{{E(DocumentTypeLabel(invoice))}} · {{E(docNo)}}</div>
              <p>Bu fatura yalnızca alıcısına özel olarak korunmaktadır. Faturayı görüntülemek ve PDF/XML indirmek için SMS veya e-posta ile iletilen <strong>8 haneli erişim kodunu</strong> girin.</p>
              {{errorHtml}}
              <form method="post" action="{{E(actionPath)}}" autocomplete="off">
                <label for="gf-code">8 haneli erişim kodu</label>
                <input id="gf-code" name="code" type="text" maxlength="9" placeholder="A8R6-H9B0" required autofocus spellcheck="false" autocomplete="one-time-code">
                <button type="submit">Faturayı görüntüle</button>
              </form>
              <div class="hint">Örnek biçim: A8R6-H9B0 (tire olmadan da yazabilirsiniz)</div>
            </main>
            <script data-cfasync="false">
            (function(){
              var el=document.getElementById('gf-code');
              if(!el)return;
              el.addEventListener('input',function(){
                var raw=el.value.toUpperCase().replace(/[^A-Z0-9]/g,'').slice(0,8);
                el.value=raw.length>4?raw.slice(0,4)+'-'+raw.slice(4):raw;
              });
            })();
            </script>
            </body>
            </html>
            """;
    }

    internal static string DecodeProviderHtml(byte[] html)
    {
        try
        {
            using var stream = new MemoryStream(html);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(1254)!.GetString(html);
        }
    }

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        s += (s.Length % 4) switch { 2 => "==", 3 => "=", 0 => string.Empty, _ => throw new FormatException() };
        return Convert.FromBase64String(s);
    }
}
