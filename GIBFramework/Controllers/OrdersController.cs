using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Documents;
using GIBFramework.Services.Orders;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/orders")]
[Authorize(Policy = Policies.OrderRead)]
public sealed class OrdersController(OrderService orders, IAuditTrail audit, ITenantContext context) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? status,
        [FromQuery] string? invoiceStatus,
        [FromQuery] string? fulfillmentStatus,
        [FromQuery] string? channel,
        [FromQuery] bool foreignOnly = false,
        [FromQuery] string? q = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? until = null,
        CancellationToken ct = default) =>
        Ok(await orders.ListAsync(context.RequireTenant(), status, invoiceStatus, fulfillmentStatus, channel, q, from, until, ct, foreignOnly));

    [HttpGet("sync-logs")]
    public async Task<IActionResult> SyncLogs(CancellationToken ct) =>
        Ok(await orders.GetSyncLogsAsync(context.RequireTenant(), ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        Ok(await orders.GetAsync(context.RequireTenant(), id, ct));

    [HttpPost]
    [Authorize(Policy = Policies.OrderManage)]
    public async Task<IActionResult> Create([FromBody] CreateOrderRequest request, CancellationToken ct)
    {
        var created = await orders.CreateAsync(context.RequireTenant(), request, context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("ORDER_CREATED", "Order", created.Id.ToString(), Data: new { created.OrderNumber, created.PayableAmount }), null, ct);
        return Ok(created);
    }

    [HttpPost("sync")]
    [Authorize(Policy = Policies.OrderManage)]
    public async Task<IActionResult> Sync(CancellationToken ct)
    {
        var imported = await orders.SyncFromIntegrationsAndInvoicesAsync(context.RequireTenant(), context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("ORDERS_SYNCED", "Order", "sync", Data: new { imported }), null, ct);
        return Ok(new { imported });
    }

    public sealed record UpdateStatusRequest(string? Status, string? FulfillmentStatus);

    [HttpPost("{id:guid}/status")]
    [Authorize(Policy = Policies.OrderManage)]
    public async Task<IActionResult> UpdateStatus(Guid id, [FromBody] UpdateStatusRequest request, CancellationToken ct)
    {
        var updated = await orders.UpdateStatusAsync(context.RequireTenant(), id, request.Status, request.FulfillmentStatus, context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("ORDER_STATUS_UPDATED", "Order", id.ToString(), Data: request), null, ct);
        return Ok(updated);
    }

    public sealed record OrderInvoiceRequest(bool SubmitToApproval = true);

    [HttpPost("{id:guid}/invoice")]
    [Authorize(Policy = Policies.OrderManage)]
    public async Task<IActionResult> CreateInvoice(Guid id, [FromBody] OrderInvoiceRequest? request, CancellationToken ct)
    {
        var (order, invoiceId) = await orders.CreateInvoiceAsync(context.RequireTenant(), id, request?.SubmitToApproval ?? true, context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("ORDER_INVOICE_CREATED", "Order", id.ToString(), Data: new { invoiceId }), null, ct);
        return Ok(new { order, invoiceId });
    }

    public sealed record BulkOrdersRequest(IReadOnlyList<Guid> OrderIds, bool SubmitToApproval = true, string? CarrierCode = null, bool UseKargonomi = true, bool SelectCheapest = true);

    [HttpPost("bulk-invoice")]
    [Authorize(Policy = Policies.OrderManage)]
    public async Task<IActionResult> BulkInvoice([FromBody] BulkOrdersRequest request, CancellationToken ct)
    {
        var t = context.RequireTenant();
        var u = context.RequireUser();
        var created = new List<Guid>();
        foreach (var oid in request.OrderIds ?? [])
        {
            var (_, invId) = await orders.CreateInvoiceAsync(t, oid, request.SubmitToApproval, u, ct);
            created.Add(invId);
        }
        await audit.AppendAsync(new AuditEntry("ORDERS_BULK_INVOICED", "Order", "bulk", Data: new { count = created.Count }), null, ct);
        return Ok(new { count = created.Count, invoiceIds = created });
    }

    public sealed record OrderCargoRequest(string CarrierCode = "Kargonomi", bool UseKargonomi = true, bool SelectCheapest = true);

    [HttpPost("{id:guid}/cargo")]
    [Authorize(Policy = Policies.OrderManage)]
    public async Task<IActionResult> CreateCargo(Guid id, [FromBody] OrderCargoRequest? request, CancellationToken ct)
    {
        var req = request ?? new OrderCargoRequest();
        var shipment = await orders.CreateCargoAsync(context.RequireTenant(), id, req.CarrierCode, req.UseKargonomi, req.SelectCheapest, context.RequireUser(), ct);
        await audit.AppendAsync(new AuditEntry("ORDER_CARGO_CREATED", "Order", id.ToString(), Data: new { shipmentId = shipment.Id, shipment.TrackingNumber }), null, ct);
        return Ok(shipment);
    }

    [HttpPost("bulk-cargo")]
    [Authorize(Policy = Policies.OrderManage)]
    public async Task<IActionResult> BulkCargo([FromBody] BulkOrdersRequest request, CancellationToken ct)
    {
        var t = context.RequireTenant();
        var u = context.RequireUser();
        var shipments = new List<Guid>();
        foreach (var oid in request.OrderIds ?? [])
        {
            var s = await orders.CreateCargoAsync(t, oid, request.CarrierCode ?? "Kargonomi", request.UseKargonomi, request.SelectCheapest, u, ct);
            shipments.Add(s.Id);
        }
        await audit.AppendAsync(new AuditEntry("ORDERS_BULK_CARGO", "Order", "bulk", Data: new { count = shipments.Count }), null, ct);
        return Ok(new { count = shipments.Count, shipmentIds = shipments });
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export(
        [FromQuery] string format = "xlsx",
        [FromQuery] string? status = null,
        [FromQuery] string? invoiceStatus = null,
        [FromQuery] string? fulfillmentStatus = null,
        [FromQuery] string? channel = null,
        [FromQuery] string? q = null,
        CancellationToken ct = default,
        [FromQuery] bool foreignOnly = false)
    {
        var items = await orders.ListAsync(context.RequireTenant(), status, invoiceStatus, fulfillmentStatus, channel, q, null, null, ct, foreignOnly, ExportService.RowLimit + 1);
        ExportService.RequireSize(items.Count);
        string[] headers = ["Sipariş No", "Kanal", "Mağaza", "Müşteri", "VKN/TCKN", "Durum", "Kargo", "Fatura", "Tutar", "Para Birimi", "Tarih"];
        await audit.AppendAsync(new AuditEntry("ORDERS_EXPORTED", "Order", format), null, ct);
        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var pdfRows = items.Select(o => (IReadOnlyList<string>)
            [
                o.OrderNumber, o.Channel, o.StoreName ?? "-", o.CustomerTitle, o.CustomerTaxId ?? "-",
                o.Status, o.FulfillmentStatus, o.InvoiceStatus, o.PayableAmount.ToString("N2"), o.Currency,
                TurkeyTime.ToTurkey(o.OrderedAt).ToString("dd.MM.yyyy HH:mm"),
            ]).ToList();
            return File(ExportService.BuildTablePdf("Sipariş Raporu", $"{items.Count} sipariş", headers, pdfRows), "application/pdf", "siparisler.pdf");
        }

        var xlsxRows = items.Select(o => (IReadOnlyList<object?>)
        [
            o.OrderNumber, o.Channel, o.StoreName ?? "-", o.CustomerTitle, o.CustomerTaxId ?? "-",
            o.Status, o.FulfillmentStatus, o.InvoiceStatus, o.PayableAmount, o.Currency, o.OrderedAt,
        ]).ToList();
        return File(ExportService.BuildXlsx("Siparişler", headers, xlsxRows),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "siparisler.xlsx");
    }
}
