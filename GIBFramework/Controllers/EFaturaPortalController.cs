using System.ComponentModel.DataAnnotations;
using GIBFramework.DAL.Tenants;
using GIBFramework.Services.Compliance;
using GIBFramework.Services.GibPortal;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace GIBFramework.Controllers;

public sealed record EFaturaPortalConnectRequest(
    GibPortalEnvironment Environment,
    [Required, StringLength(50)] string UserCode,
    [Required, StringLength(100)] string Password);

public sealed record EFaturaPortalSendRequest([StringLength(500)] string? Note = null);

[ApiController]
[Route("v3/api/efatura-portal")]
[Authorize(Policy = Policies.GibPortal, AuthenticationSchemes = "Bearer")]
[Infrastructure.GibPortal.PortalAutomationOnly]
public sealed class EFaturaPortalController(
    ITenantContext context,
    ITenantRepository tenants,
    EFaturaDirectory directory,
    EFaturaOptions options,
    EFaturaPortalService portal,
    Services.Documents.GibHtmlPdfConverter gibPdf,
    IHostEnvironment host) : ControllerBase
{
    [HttpGet("entry")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Entry(CancellationToken ct)
    {
        var company = await tenants.GetAsync(context.RequireTenant(), ct) ?? throw new NotFoundException("Firma bulunamadı.");
        if (!company.IsActive) throw new ForbiddenOperationException("TENANT_INACTIVE", "Firma etkin değil.");
        var useProduction = options.AllowProductionLogin && !host.IsDevelopment();
        var test = !useProduction;
        var enabled = options.Enabled && company.Profile.IsEFaturaRegistered && (test || options.AllowProductionLogin);
        var loginUrl = !enabled ? null : test
            ? EFaturaOptions.ValidateLoginUrl(options.TestLoginUrl, "test.efatura.gov.tr").AbsoluteUri
            : EFaturaOptions.ValidateLoginUrl(options.ProductionLoginUrl, "portal.efatura.gov.tr").AbsoluteUri;
        return Ok(new
        {
            environment = test ? "Test" : "Production",
            company = company.Profile.Title,
            identifier = EFaturaPortalService.MaskTaxId(company.Profile.TaxId),
            registered = company.Profile.IsEFaturaRegistered,
            enabled,
            loginUrl,
            directoryReady = directory.Ready && !directory.Sandbox,
            directory.AsOf
        });
    }

    [HttpGet("status")]
    [Infrastructure.GibPortal.WithoutPortalAutomation]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Status(CancellationToken ct) => Ok(await portal.StatusAsync(ct));

    [HttpPost("test-user")]
    [EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
    public async Task<IActionResult> TestUser(CancellationToken ct) => Ok(await portal.SuggestTestUserAsync(ct));

    [HttpPost("connect")]
    [EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
    public async Task<IActionResult> Connect([FromBody] EFaturaPortalConnectRequest request, CancellationToken ct) =>
        Ok(await portal.ConnectAsync(request.Environment, request.UserCode, request.Password, ct));

    [HttpPost("disconnect")]
    [Infrastructure.GibPortal.WithoutPortalAutomation]
    public async Task<IActionResult> Disconnect(CancellationToken ct)
    {
        await portal.DisconnectAsync(ct);
        return NoContent();
    }

    [HttpPost("sync-directory")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> SyncDirectory(CancellationToken ct) => Ok(await portal.SyncDirectoryAsync(ct));

    [HttpGet("documents")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Documents([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        Ok(await portal.ListDocumentsAsync(from, to, incoming: false, ct));

    [HttpGet("documents/incoming")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Incoming([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        Ok(await portal.ListDocumentsAsync(from, to, incoming: true, ct));

    [HttpGet("documents/{uuid}/html")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DocumentHtml(string uuid, [FromQuery] bool incoming = false, [FromQuery] string? type = null, CancellationToken ct = default)
    {
        var html = await portal.GetDocumentHtmlAsync(uuid, incoming, type, ct);
        Response.Headers.ContentSecurityPolicy = Services.Messaging.InvoiceDocumentService.PreviewPolicy
            + "; sandbox; frame-ancestors 'none'";
        return Content($"<!--email_off-->{html}<!--/email_off-->", "text/html; charset=utf-8");
    }

    [HttpGet("documents/{uuid}/pdf")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DocumentPdf(string uuid, [FromQuery] bool incoming = false, [FromQuery] string? type = null, CancellationToken ct = default)
    {
        var html = await portal.GetDocumentHtmlAsync(uuid, incoming, type, ct);
        var pdf = await gibPdf.TryConvertAsync(html, ct)
            ?? throw new DomainException("GIB_PDF_UNAVAILABLE", "GİB e-Fatura belgesi PDF olarak dönüştürülemedi; HTML indirin.");
        return File(pdf, "application/pdf", $"{uuid}.pdf");
    }

    [HttpPost("invoices/{id:guid}/draft")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> CreateDraft(Guid id, CancellationToken ct) =>
        Ok(await portal.CreateDraftAsync(id, ct));

    [HttpGet("invoices/{id:guid}/sign-params")]
    [Authorize(Policy = Policies.InvoiceSign)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> SignParams(Guid id, CancellationToken ct) =>
        Ok(await portal.GetSignParamsAsync(id, ct));

    [HttpPost("invoices/{id:guid}/send")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> SendDraft(Guid id, [FromBody] EFaturaPortalSendRequest? request, CancellationToken ct) =>
        Ok(Mapper.InvoiceMapper.ToView(await portal.SendApprovedDraftAsync(id, request?.Note, ct), maskPersonalData: false));

    [HttpPost("invoices/{id:guid}/delete-draft")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> DeleteDraft(Guid id, [FromBody] DTOs.ReasonRequest request, CancellationToken ct) =>
        Ok(Mapper.InvoiceMapper.ToView(await portal.DeleteDraftAsync(id, request.Reason, ct), maskPersonalData: false));

    [HttpGet("invoices/{id:guid}/html")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> InvoiceHtml(Guid id, CancellationToken ct)
    {
        var html = await portal.GetInvoiceHtmlAsync(id, ct);
        Response.Headers.ContentSecurityPolicy = Services.Messaging.InvoiceDocumentService.PreviewPolicy
            + "; sandbox; frame-ancestors 'none'";
        return Content($"<!--email_off-->{html}<!--/email_off-->", "text/html; charset=utf-8");
    }
}
