using GIBFramework.Middleware;
using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using GIBFramework.DAL.Messaging;
using GIBFramework.Models.Integrations;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Messaging;
using GIBFramework.Services.Integrations;
using GIBFramework.Services.Invoices;
using GIBFramework.Services.Messaging;

namespace GIBFramework.Controllers;

public sealed record SendInvoiceRequest(IReadOnlyList<MessageChannel> Channels, [StringLength(200)] string? Email, [StringLength(30)] string? Phone);

[ApiController]
[Route("v3/api/invoices")]
[Authorize(Policy = Policies.InvoiceRead)]
public sealed class InvoiceDeliveryController(
    InvoiceDocumentService documents,
    Services.GibPortal.GibPortalService gibPortal,
    Services.GibPortal.EFaturaPortalService efaturaPortal,
    Infrastructure.GibPortal.PortalAutomationPolicy portalAutomation,
    NotificationService notifications,
    MessageDeliveryService delivery,
    MessageRepository messages,
    IAuthorizationService authorization,
    ITenantContext context,
    IClock clock,
    IAuditTrail audit) : ControllerBase
{
    [HttpGet("{id:guid}/pdf")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Pdf(Guid id, CancellationToken ct)
    {
        var invoice = await documents.LoadAsync(context.RequireTenant(), id, ct) ?? throw new NotFoundException("Fatura bulunamadı.");
        var gibHtml = await TryResolveGibOfficialHtmlAsync(invoice, ct);
        var (pdf, isOfficialGib) = await documents.RenderPdfWithSourceAsync(invoice, ct, gibHtml);
        Response.Headers["X-Document-Source"] = isOfficialGib ? "gib" : "local";
        await audit.AppendAsync(new AuditEntry("INVOICE_PDF_DOWNLOADED", "Invoice", id.ToString()), null, ct);
        return File(pdf, "application/pdf", InvoiceDocumentService.FileBaseName(invoice) + ".pdf");
    }

    [HttpGet("{id:guid}/preview")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Preview(Guid id, CancellationToken ct)
    {
        Response.OnStarting(() =>
        {
            Response.Headers.ContentSecurityPolicy = InvoiceDocumentService.PreviewPolicy + "; sandbox; frame-ancestors 'none'";
            return Task.CompletedTask;
        });
        var invoice = await documents.LoadAsync(context.RequireTenant(), id, ct) ?? throw new NotFoundException("Fatura bulunamadı.");
        var gibHtml = await TryResolveGibOfficialHtmlAsync(invoice, ct);
        string html;
        if (!string.IsNullOrWhiteSpace(gibHtml))
        {
            Response.Headers["X-Document-Source"] = "gib";
            html = $"<!--email_off-->{InvoiceDocumentService.RestrictPreview(gibHtml)}<!--/email_off-->";
        }
        else
        {
            Response.Headers["X-Document-Source"] = "local";
            html = await documents.RenderPreviewAsync(invoice, ct);
        }

        await audit.AppendAsync(new AuditEntry("INVOICE_PREVIEWED", "Invoice", id.ToString()), null, ct);
        return Content(html, "text/html; charset=utf-8");
    }

    [HttpGet("{id:guid}/gib-preview")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GibPreview(Guid id, CancellationToken ct)
    {
        var invoice = await documents.LoadAsync(context.RequireTenant(), id, ct) ?? throw new NotFoundException("Fatura bulunamadı.");
        var gibHtml = await TryResolveGibOfficialHtmlAsync(invoice, ct);
        if (string.IsNullOrWhiteSpace(gibHtml))
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status404NotFound, "GIB_DOCUMENT_NOT_AVAILABLE", "Bu fatura için GİB'den alınmış resmî belge henüz bulunmuyor.");
        }

        Response.OnStarting(() =>
        {
            Response.Headers.ContentSecurityPolicy = InvoiceDocumentService.PreviewPolicy + "; sandbox; frame-ancestors 'none'";
            return Task.CompletedTask;
        });
        Response.Headers["X-Document-Source"] = "gib";
        await audit.AppendAsync(new AuditEntry("INVOICE_GIB_PREVIEWED", "Invoice", id.ToString()), null, ct);
        return Content($"<!--email_off-->{gibHtml}<!--/email_off-->", "text/html; charset=utf-8");
    }

    private static bool LooksLikeHtmlDocument(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return false;
        var trimmed = content.TrimStart();
        if (trimmed.StartsWith('{') && !trimmed.Contains("<html", StringComparison.OrdinalIgnoreCase) && !trimmed.Contains("<table", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return trimmed.Contains('<');
    }

    private async Task<string?> TryResolveGibOfficialHtmlAsync(Invoice invoice, CancellationToken ct)
    {
        var stored = await documents.TryGetOriginalHtmlAsync(invoice, ct);
        if (LooksLikeHtmlDocument(stored))
        {
            return stored;
        }

        if (!portalAutomation.Allowed || invoice.IssuanceChannel != IssuanceChannel.GibPortal)
        {
            return null;
        }

        if (invoice.DocumentType == EDocumentType.EArsiv)
        {
            try
            {
                var live = await gibPortal.GetHtmlAsync(invoice.Id, ct);
                if (LooksLikeHtmlDocument(live)) return live;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Portal session may not be connected; fall through cleanly.
            }
        }

        if (invoice.DocumentType == EDocumentType.EFatura)
        {
            try
            {
                var live = await efaturaPortal.GetDocumentHtmlAsync(invoice.Uuid.ToString("D"), incoming: false, invoice.TypeCode.ToString(), ct);
                if (LooksLikeHtmlDocument(live)) return live;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // e-Fatura portal session may not be connected or draft not yet sent.
            }
        }

        return null;
    }

    [HttpGet("{id:guid}/share-link")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    public async Task<IActionResult> ShareLink(Guid id, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var invoice = await documents.LoadAsync(tenantId, id, ct) ?? throw new NotFoundException("Fatura bulunamadı.");
        await RequireShareableAsync(invoice, ct);
        await audit.AppendAsync(new AuditEntry("INVOICE_LINK_CREATED", "Invoice", id.ToString()), null, ct);
        var url = documents.PublicLink(tenantId, id);
        var accessCode = documents.ResolveAccessCode(invoice);
        return Ok(new { url, pdfUrl = $"{url}/fatura.pdf", accessCode, expiresInDays = InvoiceDocumentService.LinkLifetime.TotalDays });
    }

    [HttpPost("{id:guid}/send")]
    public async Task<IActionResult> Send(Guid id, [FromBody] SendInvoiceRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await CanShareAsync())
        {
            return Forbid();
        }

        var tenantId = context.RequireTenant();
        var invoice = await documents.LoadAsync(tenantId, id, ct) ?? throw new NotFoundException("Fatura bulunamadı.");
        await RequireShareableAsync(invoice, ct);

        if (request.Channels is not { Count: > 0 })
        {
            throw new ValidationFailedException("SEND_CHANNEL", "En az bir gönderim kanalı seçin.", []);
        }

        var email = string.IsNullOrWhiteSpace(request.Email) ? invoice.Customer.Email : request.Email.Trim();
        var phone = string.IsNullOrWhiteSpace(request.Phone) ? invoice.Customer.Phone : request.Phone.Trim();
        var accessCode = documents.ResolveAccessCode(invoice);
        var publicUrl = documents.PublicLink(tenantId, id);
        var values = EventRouter.InvoiceValues(invoice, publicUrl, documents.PanelLink(id), accessCode);
        values["kullanici.ad"] = invoice.Customer.Title;
        var result = await notifications.NotifyAsync(new NotificationRequest(
            tenantId,
            TemplateKeys.InvoiceIssued,
            [new NotificationRecipient(invoice.Customer.Title, email, phone)],
            values,
            context.RequireUser(),
            "Invoice",
            id.ToString(),
            [new MessageAttachmentRef("InvoicePdf", id), new MessageAttachmentRef("InvoiceHtml", id), new MessageAttachmentRef("InvoiceXml", id)],
            Channels: request.Channels,
            Force: true,
            Hold: true), ct);

        var deliveries = new List<MessageView>(result.MessageIds.Count);
        foreach (var messageId in result.MessageIds)
        {
            var claimed = await messages.ClaimByIdAsync(tenantId, messageId, clock.UtcNow, TimeSpan.FromMinutes(5), ct);
            if (claimed is not null)
            {
                claimed.Attempts = int.MaxValue;
                await delivery.DeliverAsync(claimed, ct);
            }

            if (await messages.GetAsync(tenantId, messageId, ct) is { } final)
            {
                deliveries.Add(MessageView.From(final));
            }
        }

        if (deliveries.Count > 0)
        {
            await audit.AppendAsync(new AuditEntry("INVOICE_DELIVERED_DIRECT", "Invoice", id.ToString()), null, ct);
        }

        return Ok(new
        {
            queued = result.Queued,
            sent = deliveries.Count(m => m.Status == MessageStatus.Sent),
            failed = deliveries.Count(m => m.Status == MessageStatus.Failed),
            skipped = result.Skipped,
            accessCode,
            publicUrl,
            deliveries,
        });
    }

    private async Task<bool> CanShareAsync() =>
        (await authorization.AuthorizeAsync(User, Policies.InvoiceCreate)).Succeeded
        || (await authorization.AuthorizeAsync(User, Policies.InvoiceTransmit)).Succeeded;

    private async Task RequireShareableAsync(Invoice invoice, CancellationToken ct)
    {
        if (!await documents.HasShareableEvidenceAsync(invoice, ct))
        {
            throw new DomainException("INVOICE_NOT_ISSUED", "Fatura dış paylaşım için uygun değil.");
        }
    }
}

[ApiController]
[Route("v3/api/integrations")]
[Authorize(Policy = Policies.IntegrationManage)]
public sealed class IntegrationsController(IntegrationService integrations) : ControllerBase
{
    [HttpGet("catalog")]
    public IActionResult Catalog() => Ok(new
    {
        kinds = IntegrationCatalog.All,
        events = InvoiceEvents.Catalog.Select(e => new { code = e.Code, label = e.Label }),
        signatureHeader = IntegrationService.SignatureHeader,
    });

    [HttpGet]
    public async Task<IReadOnlyList<IntegrationView>> List(CancellationToken ct) => await integrations.ListAsync(ct);

    [HttpGet("{id:guid}")]
    public async Task<IntegrationView> Get(Guid id, CancellationToken ct) => await integrations.GetAsync(id, ct);

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveIntegrationRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await integrations.CreateAsync(request, ct));

    [HttpPut("{id:guid}")]
    [HttpPost("{id:guid}/update")]
    public async Task<IntegrationView> Update(Guid id, [FromBody] SaveIntegrationRequest request, CancellationToken ct) => await integrations.UpdateAsync(id, request, ct);

    [HttpDelete("{id:guid}")]
    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await integrations.DeleteAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/rotate-secret")]
    public async Task<IntegrationView> Rotate(Guid id, CancellationToken ct) => await integrations.RotateSecretAsync(id, ct);

    [HttpGet("{id:guid}/setup")]
    public async Task<IntegrationSetup> Setup(Guid id, CancellationToken ct) => await integrations.SetupAsync(id, ct);

    [HttpGet("{id:guid}/deliveries")]
    public async Task<IReadOnlyList<IntegrationDelivery>> Deliveries(Guid id, CancellationToken ct) => await integrations.DeliveriesAsync(id, ct);

    [HttpPost("{id:guid}/deliveries/{deliveryId:guid}/retry")]
    public async Task<IActionResult> Retry(Guid id, Guid deliveryId, CancellationToken ct) =>
        await integrations.RetryAsync(id, deliveryId, ct) ? NoContent() : Conflict();

    [HttpPost("{id:guid}/sync")]
    public async Task<IActionResult> Sync(Guid id, CancellationToken ct) => Ok(await integrations.SyncAsync(id, ct));

    [HttpPost("{id:guid}/test")]
    public async Task<IntegrationDelivery> Test(Guid id, CancellationToken ct) => await integrations.TestAsync(id, ct);
}

[ApiController]
[Route("v3/api/hooks")]
[AllowAnonymous]
public sealed class HooksController(IntegrationService integrations) : ControllerBase
{
    public const string RateLimitPolicy = "hooks";

    [HttpPost("{id:guid}")]
    [EnableRateLimiting(RateLimitPolicy)]
    [RequestSizeLimit(1024 * 1024)]
    [RawBody]
    public async Task<IActionResult> Receive(Guid id, CancellationToken ct)
    {
        var result = await integrations.ReceiveAsync(id, Request.Body, Request.ContentLength, Request.Headers, ct);
        return StatusCode(result.StatusCode, result.Body);
    }
}

[ApiController]
[Route("f")]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class PublicInvoiceController(InvoiceDocumentService documents, IAuditTrail audit, IMemoryCache cache) : ControllerBase
{
    public const string RateLimitPolicy = "public";
    private const int MaxUnlockFailures = 5;
    private static readonly TimeSpan UnlockLockoutWindow = TimeSpan.FromMinutes(15);

    [HttpGet("{token}")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<IActionResult> View(string token, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        var resolved = await ResolveAsync(token, ct);
        if (resolved is not var (invoice, directDownload))
        {
            Response.Headers.ContentSecurityPolicy = InvoiceDocumentService.PreviewPolicy + "; frame-ancestors 'none'";
            return new ContentResult { Content = NotFoundPage, ContentType = "text/html; charset=utf-8", StatusCode = StatusCodes.Status404NotFound };
        }

        if (!IsAuthorized(invoice, directDownload, token))
        {
            Response.Headers.ContentSecurityPolicy = InvoiceDocumentService.GatePolicy + "; frame-ancestors 'none'";
            return Content(InvoiceDocumentService.RenderCodeGateHtml(invoice, $"/f/{Uri.EscapeDataString(token)}", null), "text/html; charset=utf-8", Encoding.UTF8);
        }

        Response.Headers.ContentSecurityPolicy = InvoiceDocumentService.PreviewPolicy + "; frame-ancestors 'none'";
        await audit.AppendSystemAsync(invoice.TenantId, new AuditEntry("INVOICE_LINK_VIEWED", "Invoice", invoice.Id.ToString()), null, ct);
        return Content(await documents.RenderDeliveryHtmlAsync(invoice, publicView: true, token, ct), "text/html; charset=utf-8", Encoding.UTF8);
    }

    [HttpPost("{token}")]
    [EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
    public async Task<IActionResult> Unlock(string token, [FromForm] string? code, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers.ContentSecurityPolicy = InvoiceDocumentService.GatePolicy + "; frame-ancestors 'none'";
        var resolved = await ResolveAsync(token, ct);
        if (resolved is not var (invoice, _))
        {
            return new ContentResult { Content = NotFoundPage, ContentType = "text/html; charset=utf-8", StatusCode = StatusCodes.Status404NotFound };
        }

        var clientIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var failKey = $"gf:unlock-fail:{invoice.Id:N}:{clientIp}";
        if (cache.TryGetValue<int>(failKey, out var failures) && failures >= MaxUnlockFailures)
        {
            await audit.AppendSystemAsync(invoice.TenantId, new AuditEntry("INVOICE_LINK_CODE_LOCKED", "Invoice", invoice.Id.ToString(), "Failure"), null, ct);
            return new ContentResult
            {
                Content = InvoiceDocumentService.RenderCodeGateHtml(invoice, $"/f/{Uri.EscapeDataString(token)}", "Çok fazla hatalı kod denemesi yapıldı. Güvenlik nedeniyle erişim geçici olarak kısıtlandı; lütfen 15 dakika sonra tekrar deneyin."),
                ContentType = "text/html; charset=utf-8",
                StatusCode = StatusCodes.Status429TooManyRequests,
            };
        }

        if (!AccessCode.Matches(documents.ResolveAccessCode(invoice), code))
        {
            cache.Set(failKey, failures + 1, UnlockLockoutWindow);
            await audit.AppendSystemAsync(invoice.TenantId, new AuditEntry("INVOICE_LINK_CODE_FAILED", "Invoice", invoice.Id.ToString(), "Failure"), null, ct);
            return new ContentResult
            {
                Content = InvoiceDocumentService.RenderCodeGateHtml(invoice, $"/f/{Uri.EscapeDataString(token)}", "Girdiğiniz 8 haneli erişim kodu hatalı. Lütfen SMS veya e-posta mesajınızdaki kodu kontrol edin."),
                ContentType = "text/html; charset=utf-8",
                StatusCode = StatusCodes.Status401Unauthorized,
            };
        }

        cache.Remove(failKey);

        Response.Cookies.Append(CookieName(invoice.Id), documents.BuildUnlockToken(invoice.Id), new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
            Path = $"{Request.PathBase}/f/{Uri.EscapeDataString(token)}",
            MaxAge = InvoiceDocumentService.UnlockLifetime,
        });
        await audit.AppendSystemAsync(invoice.TenantId, new AuditEntry("INVOICE_LINK_UNLOCKED", "Invoice", invoice.Id.ToString()), null, ct);
        return Redirect($"/f/{Uri.EscapeDataString(token)}");
    }

    [HttpGet("{token}/fatura.pdf")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<IActionResult> Pdf(string token, CancellationToken ct)
    {
        var resolved = await ResolveAsync(token, ct);
        if (resolved is not var (invoice, directDownload))
        {
            return NotFound();
        }

        if (!IsAuthorized(invoice, directDownload, token))
        {
            if (!string.IsNullOrEmpty(Request.Headers["X-Invoice-Code"]))
            {
                return Unauthorized();
            }

            return Redirect($"/f/{Uri.EscapeDataString(token)}");
        }

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.ContentDisposition = $"inline; filename=\"{InvoiceDocumentService.FileBaseName(invoice)}.pdf\"";
        await audit.AppendSystemAsync(invoice.TenantId, new AuditEntry("INVOICE_LINK_PDF", "Invoice", invoice.Id.ToString()), null, ct);
        return File(await documents.RenderPdfAsync(invoice, ct), "application/pdf");
    }

    [HttpGet("{token}/fatura.html")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<IActionResult> Html(string token, CancellationToken ct)
    {
        var resolved = await ResolveAsync(token, ct);
        if (resolved is not var (invoice, directDownload))
        {
            return NotFound();
        }

        if (!IsAuthorized(invoice, directDownload, token))
        {
            if (!string.IsNullOrEmpty(Request.Headers["X-Invoice-Code"]))
            {
                return Unauthorized();
            }

            return Redirect($"/f/{Uri.EscapeDataString(token)}");
        }

        Response.Headers.CacheControl = "private, no-store";
        await audit.AppendSystemAsync(invoice.TenantId, new AuditEntry("INVOICE_LINK_HTML", "Invoice", invoice.Id.ToString()), null, ct);
        var html = await documents.RenderDeliveryHtmlAsync(invoice, publicView: false, token: null, ct);
        return File(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", InvoiceDocumentService.FileBaseName(invoice) + ".html");
    }

    [HttpGet("{token}/xml")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<IActionResult> Xml(string token, CancellationToken ct)
    {
        var resolved = await ResolveAsync(token, ct);
        if (resolved is not var (invoice, directDownload))
        {
            return NotFound();
        }

        if (!IsAuthorized(invoice, directDownload, token))
        {
            if (!string.IsNullOrEmpty(Request.Headers["X-Invoice-Code"]))
            {
                return Unauthorized();
            }

            return Redirect($"/f/{Uri.EscapeDataString(token)}");
        }

        var xml = await documents.BestXmlAsync(invoice, ct);
        if (xml is not { Length: > 0 })
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";
        await audit.AppendSystemAsync(invoice.TenantId, new AuditEntry("INVOICE_LINK_XML", "Invoice", invoice.Id.ToString()), null, ct);
        return File(xml, "application/xml", InvoiceDocumentService.FileBaseName(invoice) + ".xml");
    }

    private bool IsAuthorized(Invoice invoice, bool directDownload, string token) =>
        directDownload || documents.IsUnlocked(
            invoice,
            Request.Cookies[CookieName(invoice.Id)],
            Request.Headers["X-Invoice-Code"].FirstOrDefault());

    private static string CookieName(Guid invoiceId) => "__gf_inv_" + invoiceId.ToString("N")[..12];

    private async Task<(Invoice Invoice, bool DirectDownload)?> ResolveAsync(string token, CancellationToken ct)
    {
        if (documents.ReadToken(token) is { } ids
            && await documents.LoadAsync(ids.TenantId, ids.InvoiceId, ct) is { } invoice
            && await documents.HasShareableEvidenceAsync(invoice, ct))
        {
            return (invoice, ids.DirectDownload);
        }

        return null;
    }

    private const string NotFoundPage = """
        <!doctype html><html lang="tr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Fatura bulunamadı</title>
        <style>body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;background:#f4f7fb;font-family:'Segoe UI',Arial,sans-serif;color:#1f2933}
        .c{background:#fff;padding:36px 40px;border-radius:14px;box-shadow:0 4px 24px rgba(15,40,80,.08);max-width:420px;text-align:center}h1{font-size:20px;margin:0 0 8px}p{color:#6b7684;margin:0}</style></head>
        <body><div class="c"><h1>Fatura bulunamadı</h1><p>Bağlantı geçersiz veya süresi dolmuş. Faturayı düzenleyen firmadan yeni bağlantı isteyin.</p></div></body></html>
        """;
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class RawBodyAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.ValueProviderFactories.RemoveType<FormValueProviderFactory>();
        context.ValueProviderFactories.RemoveType<FormFileValueProviderFactory>();
        context.ValueProviderFactories.RemoveType<JQueryFormValueProviderFactory>();
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
