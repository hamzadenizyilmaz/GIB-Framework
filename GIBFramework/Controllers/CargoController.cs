using GIBFramework.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GIBFramework.DTOs;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Cargo;
using GIBFramework.Services.Documents;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/cargo")]
[Authorize(Policy = Policies.CargoRead)]
public sealed class CargoController(CargoService cargo, IAuditTrail audit, ITenantContext context) : ControllerBase
{
    [HttpGet("providers/capabilities")]
    public async Task<IActionResult> Capabilities(CancellationToken ct) => Ok(await cargo.GetCapabilitiesAsync(ct));

    [HttpGet("carriers")]
    public async Task<IActionResult> Carriers(CancellationToken ct) =>
        Ok(await cargo.ListCarriersAsync(context.RequireTenant(), context.RequireUser(), ct));

    [HttpPost("carriers/sync-customers")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> SyncCustomers(CancellationToken ct)
    {
        var t = context.RequireTenant();
        await cargo.EnsureCarriersSeededAsync(t, context.RequireUser(), syncCustomers: true, ct);
        await audit.AppendAsync(new AuditEntry("CARGO_CARRIERS_SYNCED_TO_CUSTOMERS", "Cargo", "carriers"), null, ct);
        return Ok(await cargo.ListCarriersAsync(t, context.RequireUser(), ct));
    }

    [HttpPut("carriers/{code}")]
    [HttpPost("carriers/{code}/update")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> UpdateCarrier(string code, [FromBody] UpdateCargoCarrierRequest request, CancellationToken ct)
    {
        var updated = await cargo.UpdateCarrierAsync(context.RequireTenant(), code, request, context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("CARGO_CARRIER_UPDATED", "Cargo", code, Data: new { updated.BrandName, updated.TaxId }), null, ct);
        return Ok(updated);
    }

    [HttpPost("carriers/{code}/test")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> TestCarrier(string code, CancellationToken ct)
    {
        var (connected, httpStatus, message) = await cargo.TestCarrierAsync(context.RequireTenant(), code, context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("CARGO_CARRIER_TESTED", "Cargo", code, Data: new { connected, httpStatus }), null, ct);
        return Ok(new { connected, httpStatus, message });
    }

    [HttpPost("carriers/{code}/resources")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> FetchCarrierResources(string code, [FromBody] FetchCarrierResourcesRequest? request, CancellationToken ct) =>
        Ok(await cargo.FetchCarrierResourcesAsync(context.RequireTenant(), code, request, context.RequireUser(), ct));

    [HttpPost("quotes")]
    public async Task<IActionResult> Quotes([FromBody] CargoQuoteRequest request, CancellationToken ct) =>
        Ok(await cargo.CompareQuotesLiveAsync(context.RequireTenant(), context.RequireUser(), request, ct));

    [HttpGet("shipments")]
    public async Task<IActionResult> Shipments([FromQuery] string? status, [FromQuery] string? q, CancellationToken ct) =>
        Ok(await cargo.ListShipmentsAsync(context.RequireTenant(), status, q, ct));

    [HttpGet("shipments/{id:guid}")]
    public async Task<IActionResult> Shipment(Guid id, CancellationToken ct) =>
        Ok(await cargo.GetShipmentAsync(context.RequireTenant(), id, ct));

    [HttpPost("shipments")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> CreateShipment([FromBody] CreateCargoShipmentRequest request, CancellationToken ct)
    {
        var created = await cargo.CreateShipmentAsync(context.RequireTenant(), request, context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("CARGO_SHIPMENT_CREATED", "CargoShipment", created.Id.ToString(),
            Data: new { created.CarrierCode, created.TrackingNumber, created.Status, created.ConfirmedPrice }), null, ct);
        return Ok(created);
    }

    [HttpPost("shipments/{id:guid}/confirm")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> ConfirmShipment(Guid id, [FromBody] ConfirmCargoShipmentRequest? request, CancellationToken ct)
    {
        var confirmed = await cargo.ConfirmShipmentAsync(context.RequireTenant(), id, request ?? new ConfirmCargoShipmentRequest(), context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("CARGO_SHIPMENT_CONFIRMED", "CargoShipment", id.ToString(),
            Data: new { confirmed.CarrierCode, confirmed.TrackingNumber, confirmed.ConfirmedPrice }), null, ct);
        return Ok(confirmed);
    }

    [HttpPost("shipments/{id:guid}/sync")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> SyncTracking(Guid id, CancellationToken ct)
    {
        var updated = await cargo.SyncTrackingAsync(context.RequireTenant(), id, ct);
        await audit.AppendAsync(new AuditEntry("CARGO_TRACKING_SYNCED", "CargoShipment", id.ToString(), Data: new { updated.Status, updated.TrackingNumber }), null, ct);
        return Ok(updated);
    }

    [HttpPost("shipments/{id:guid}/notify")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> NotifyRecipient(Guid id, [FromBody] NotifyCargoShipmentRequest? request, CancellationToken ct)
    {
        var res = await cargo.SendShipmentNotificationAsync(context.RequireTenant(), id, request?.Email, request?.Phone, force: true, ct);
        await audit.AppendAsync(new AuditEntry("CARGO_NOTIFICATION_SENT", "CargoShipment", id.ToString(),
            Result: res.SmsSent || res.EmailSent ? "Success" : "Failure",
            Data: new { res.SmsSent, res.EmailSent, res.Message }), null, ct);
        return Ok(res);
    }

    [HttpPost("shipments/{id:guid}/cancel")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> CancelShipment(Guid id, [FromBody] ReasonRequest? request, CancellationToken ct)
    {
        var updated = await cargo.CancelShipmentAsync(context.RequireTenant(), id, request?.Reason ?? "Kullanıcı talebi", context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("CARGO_SHIPMENT_CANCELLED", "CargoShipment", id.ToString(), Data: new { updated.CancellationReason }), null, ct);
        return Ok(updated);
    }

    [HttpPost("/v3/api/hooks/kargonomi/{tenantId:guid}")]
    [AllowAnonymous]
    [RequestSizeLimit(512 * 1024)]
    public async Task<IActionResult> KargonomiWebhook(Guid tenantId, CancellationToken ct)
    {
        using var sr = new StreamReader(Request.Body);
        var body = await sr.ReadToEndAsync(ct);
        var token = Request.Headers["X-Kargonomi-Token"].FirstOrDefault() ?? Request.Headers["X-Webhook-Token"].FirstOrDefault();
        var ok = await cargo.HandleWebhookAsync(tenantId, token, body, ct);
        return ok ? Ok(new { accepted = true }) : ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, "WEBHOOK_INVALID_SECRET", "Webhook gizli anahtarı doğrulanamadı.");
    }

    public sealed record AdvanceStatusRequest(string Status, string Location, string Description);

    [HttpPost("shipments/{id:guid}/status")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> AdvanceStatus(Guid id, [FromBody] AdvanceStatusRequest request, CancellationToken ct)
    {
        if (string.Equals(request.Status.Trim(), "İptal Edildi", StringComparison.OrdinalIgnoreCase))
            return await CancelShipment(id, new ReasonRequest(string.IsNullOrWhiteSpace(request.Description) ? "Panelden iptal" : request.Description), ct);
        var updated = await cargo.AdvanceStatusAsync(context.RequireTenant(), id, request.Status, request.Location, request.Description, ct);
        await audit.AppendAsync(new AuditEntry("CARGO_STATUS_UPDATED", "CargoShipment", id.ToString(), Data: new { request.Status }), null, ct);
        return Ok(updated);
    }

    [HttpGet("shipments/{id:guid}/label")]
    public async Task<IActionResult> Label(Guid id, [FromQuery] bool refresh = false, CancellationToken ct = default)
    {
        var pdf = await cargo.GetLabelPdfAsync(context.RequireTenant(), id, refresh, ct);
        await audit.AppendAsync(new AuditEntry("CARGO_LABEL_DOWNLOADED", "CargoShipment", id.ToString(), Data: new { refresh }), null, ct);
        return File(pdf, "application/pdf", $"kargo-etiket-{id:N}.pdf");
    }

    [HttpPost("shipments/{id:guid}/label/refresh")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> RefreshLabel(Guid id, CancellationToken ct)
    {
        var pdf = await cargo.GetLabelPdfAsync(context.RequireTenant(), id, forceRefresh: true, ct);
        await audit.AppendAsync(new AuditEntry("CARGO_LABEL_REFRESHED", "CargoShipment", id.ToString(), Data: new { size = pdf.Length }), null, ct);
        return Ok(new { refreshed = true, sizeBytes = pdf.Length, mimeType = "application/pdf" });
    }

    [HttpGet("returns")]
    public async Task<IActionResult> ReturnCodes(CancellationToken ct) =>
        Ok(await cargo.ListReturnCodesAsync(context.RequireTenant(), ct));

    [HttpGet("returns/{id:guid}")]
    public async Task<IActionResult> ReturnCode(Guid id, CancellationToken ct) =>
        Ok(await cargo.GetReturnCodeAsync(context.RequireTenant(), id, ct));

    [HttpPost("returns")]
    [Authorize(Policy = Policies.CargoManage)]
    public async Task<IActionResult> CreateReturnCode([FromBody] CreateCargoReturnCodeRequest request, CancellationToken ct)
    {
        var created = await cargo.CreateReturnCodeAsync(context.RequireTenant(), request, context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("CARGO_RETURN_CODE_CREATED", "CargoReturn", created.Id.ToString(), Data: new { created.ReturnCode, created.CarrierCode }), null, ct);
        return Ok(created);
    }

    [HttpGet("shipments/export")]
    public async Task<IActionResult> ExportShipments([FromQuery] string format = "xlsx", [FromQuery] string? status = null, [FromQuery] string? q = null, CancellationToken ct = default)
    {
        var items = await cargo.ListShipmentsAsync(context.RequireTenant(), status, q, ct, ExportService.RowLimit + 1);
        ExportService.RequireSize(items.Count);
        string[] headers = ["Takip No", "Barkod", "Kargo Firması", "Alıcı", "İl / İlçe", "Desi", "Tutar (TL)", "Durum", "Tarih"];
        await audit.AppendAsync(new AuditEntry("CARGO_EXPORTED", "Cargo", format), null, ct);
        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var pdfRows = items.Select(s => (IReadOnlyList<string>)
            [
                s.TrackingNumber ?? "-", s.Barcode ?? "-", s.CarrierName, s.ReceiverName,
                $"{s.ReceiverCity} / {s.ReceiverDistrict}", s.Desi.ToString("0.##"),
                (s.ConfirmedPrice ?? s.QuotedPrice).ToString("N2"), s.Status, TurkeyTime.ToTurkey(s.CreatedAt).ToString("dd.MM.yyyy HH:mm"),
            ]).ToList();
            return File(ExportService.BuildTablePdf("Kargo Gönderi Raporu", $"{items.Count} gönderi", headers, pdfRows), "application/pdf", "kargo-gonderileri.pdf");
        }

        var xlsxRows = items.Select(s => (IReadOnlyList<object?>)
        [
            s.TrackingNumber ?? "-", s.Barcode ?? "-", s.CarrierName, s.ReceiverName,
            $"{s.ReceiverCity} / {s.ReceiverDistrict}", s.Desi, s.ConfirmedPrice ?? s.QuotedPrice, s.Status, s.CreatedAt,
        ]).ToList();
        return File(ExportService.BuildXlsx("Kargo Gönderileri", headers, xlsxRows),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "kargo-gonderileri.xlsx");
    }
}
