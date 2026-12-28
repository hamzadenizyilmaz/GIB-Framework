using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using GIBFramework.DTOs;
using GIBFramework.Mapper;
using GIBFramework.Services.GibPortal;

namespace GIBFramework.Controllers;

public sealed record GibPortalConnectRequest(
    GibPortalEnvironment Environment,
    [Required, StringLength(50)] string UserCode,
    [Required, StringLength(100)] string Password);

public sealed record GibPortalSignRequest([StringLength(6)] string? SmsCode);

[ApiController]
[Route("v3/api/gib-portal")]
[Authorize(Policy = Policies.GibPortal, AuthenticationSchemes = "Bearer")]
[Infrastructure.GibPortal.PortalAutomationOnly]
public sealed class GibPortalController(GibPortalService portal, Services.Documents.GibHtmlPdfConverter gibPdf) : ControllerBase
{
    [HttpGet("status")]
    [Infrastructure.GibPortal.WithoutPortalAutomation]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Status(CancellationToken ct) => Ok(await portal.StatusAsync(ct));

    [HttpPost("connect")]
    [EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
    public async Task<IActionResult> Connect([FromBody] GibPortalConnectRequest request, CancellationToken ct) =>
        Ok(await portal.ConnectAsync(request.Environment, request.UserCode, request.Password, ct));

    [HttpPost("test-user")]
    [EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
    public async Task<IActionResult> TestUser(CancellationToken ct) => Ok(await portal.SuggestTestUserAsync(ct));

    [HttpPost("disconnect")]
    [Infrastructure.GibPortal.WithoutPortalAutomation]
    public async Task<IActionResult> Disconnect(CancellationToken ct)
    {
        await portal.DisconnectAsync(ct);
        return NoContent();
    }

    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct) => Ok(await portal.GetUserInfoAsync(ct));

    [HttpGet("documents")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Documents([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        Ok((await portal.ListDocumentsAsync(from, to, ct)).Select(r => new
        {
            r.Ettn,
            r.DocumentNumber,
            r.RecipientTaxId,
            r.RecipientTitle,
            r.DocumentDate,
            r.ApprovalStatus,
            r.IsApproved,
            raw = r.Raw,
        }));

    [HttpGet("documents/issued-to-me")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> IssuedToMe([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        Ok(await portal.ListIssuedToMeAsync(from, to, ct));

    [HttpGet("documents/{ettn}/html")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DocumentHtml(string ettn, [FromQuery] bool approved, CancellationToken ct)
    {
        var html = await portal.GetDocumentHtmlAsync(ettn, approved, ct);
        Response.Headers.ContentSecurityPolicy = Services.Messaging.InvoiceDocumentService.PreviewPolicy
            + "; sandbox; frame-ancestors 'none'";
        return Content($"<!--email_off-->{html}<!--/email_off-->", "text/html; charset=utf-8");
    }

    [HttpGet("documents/{ettn}/download")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DownloadDocument(string ettn, [FromQuery] string kind = "zip", [FromQuery] bool approved = true, CancellationToken ct = default)
    {
        if (string.Equals(kind, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var html = await portal.GetDocumentHtmlAsync(ettn, approved, ct);
            var pdf = await gibPdf.TryConvertAsync(html, ct)
                ?? throw new DomainException("GIB_PDF_UNAVAILABLE", "GİB belgesi PDF olarak dönüştürülemedi; HTML veya ZIP indirin.");
            return File(pdf, "application/pdf", $"{ettn}.pdf");
        }

        var (bytes, contentType, extension) = await portal.DownloadDocumentAsync(ettn, kind, approved, ct);
        return File(bytes, contentType, $"{ettn}.{extension}");
    }

    [HttpGet("recipients/{taxId}")]
    public async Task<IActionResult> Recipient(string taxId, CancellationToken ct)
    {
        if (!TaxIdentifier.TryParse(taxId, out _, out var error))
        {
            throw new ValidationFailedException(error.Code, error.Message, []);
        }

        return Ok(await portal.LookupRecipientAsync(taxId, ct));
    }

    [HttpPost("invoices/{id:guid}/draft")]
    public async Task<IActionResult> Draft(Guid id, CancellationToken ct) => Ok(await portal.CreateDraftAsync(id, ct));

    [HttpGet("invoices/{id:guid}/html")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Html(Guid id, CancellationToken ct) =>
        Content($"<!--email_off-->{await portal.GetHtmlAsync(id, ct)}<!--/email_off-->", "text/html; charset=utf-8");

    [HttpPost("invoices/{id:guid}/delete-draft")]
    public async Task<InvoiceView> DeleteDraft(Guid id, [FromBody] ReasonRequest request, CancellationToken ct) =>
        (await portal.DeleteDraftAsync(id, request.Reason, ct)).ToView(maskPersonalData: false);

    [HttpPost("invoices/{id:guid}/sms")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> Sms(Guid id, CancellationToken ct) => Ok(await portal.SendSmsAsync(id, ct));

    [HttpPost("invoices/{id:guid}/sign")]
    [Infrastructure.Background.AllowDuringMaintenance]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<InvoiceView> Sign(Guid id, [FromBody] GibPortalSignRequest request, CancellationToken ct) =>
        (await portal.SignAsync(id, request.SmsCode, ct)).ToView(maskPersonalData: false);

    [HttpPost("invoices/{id:guid}/cancel")]
    [Authorize(Policy = Policies.InvoiceCancel)]
    public async Task<IActionResult> Cancel(Guid id, [FromBody] ReasonRequest request, CancellationToken ct) =>
        Ok(new { message = await portal.RequestCancellationAsync(id, request.Reason, ct) });
}
