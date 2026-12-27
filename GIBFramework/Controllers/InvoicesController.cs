using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GIBFramework.DAL.Invoices;
using GIBFramework.DTOs;
using GIBFramework.Mapper;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Cargo;
using GIBFramework.Services.Documents;
using GIBFramework.Services.Invoices;
using GIBFramework.Services.Orders;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/invoices")]
[Authorize(Policy = Policies.InvoiceRead)]
public sealed class InvoicesController(
    InvoiceService service,
    OrderService orderService,
    CargoService cargoService,
    Services.Messaging.InvoiceDocumentService documents,
    IAuditTrail audit,
    IAuthorizationService authorization,
    ITenantContext context,
    WorkflowOptions workflow,
    Services.Auth.DemoOptions demo) : ControllerBase
{
    private bool Mask => !Policies.Map[Policies.InvoiceFullDocument].Any(User.IsInRole);

    private InvoiceView ToView(Invoice invoice) =>
        invoice.ToView(Mask, Mask ? null : documents.ResolveAccessCode(invoice), documents.IsShareableForEnvironment(invoice));

    private InvoicePage MaskPage(InvoicePage page) => !Mask ? page : page with
    {
        Items = page.Items.Select(item => item.CustomerTaxId.Length == 11
            ? item with { CustomerTaxId = TaxIdentifier.TryParse(item.CustomerTaxId, out var taxId, out _) ? taxId.Masked() : "***" }
            : item).ToArray(),
    };

    [HttpPost]
    [Authorize(Policy = Policies.InvoiceCreate)]
    public async Task<ActionResult<InvoiceView>> Create(
        [FromBody] CreateInvoiceRequest request,
        [FromHeader(Name = GibFrameworkHeaders.IdempotencyKey)] string? idempotencyKey,
        CancellationToken ct)
    {
        var tenantId = context.TenantId ?? throw new ValidationFailedException("TENANT_REQUIRED", "Firma seçimi zorunludur.", []);
        var actor = context.RequireUser();
        var draft = request.ToDraft();

        if (draft.OrderId is { } oid)
        {
            var ord = await orderService.GetAsync(tenantId, oid, ct);
            if (ord.Status is "Cancelled" or "Returned")
                throw new ConflictException("ORDER_CANCELLED_INVOICE", "İptal veya iade edilmiş sipariş için fatura oluşturulamaz.");
            if (ord.InvoiceId is not null)
                throw new ConflictException("ORDER_ALREADY_INVOICED", $"Seçilen sipariş zaten faturalanmış ({ord.InvoiceId}).");
            draft.OrderNumber ??= ord.OrderNumber;
            if (draft.OrderNumber == ord.OrderNumber) draft.OrderDate = DateOnly.FromDateTime(TurkeyTime.ToTurkey(ord.OrderedAt).DateTime);
            if (ord.CargoShipmentId is { } csId && draft.CargoShipmentId is null)
            {
                try
                {
                    var ship = await cargoService.GetShipmentAsync(tenantId, csId, ct);
                    draft.CargoShipmentId = ship.Id;
                    draft.DeliveryMode ??= "Cargo";
                    draft.CargoCarrierCode ??= ship.CarrierCode;
                    draft.CargoCarrierName ??= ship.CarrierName;
                    draft.CargoTrackingNumber ??= ship.TrackingNumber;
                }
                catch (NotFoundException) { }
            }
        }

        if (!string.IsNullOrWhiteSpace(draft.CargoCarrierCode) && draft.CargoCarrierCode != "Physical")
        {
            var carrier = await cargoService.FindCarrierAsync(tenantId, draft.CargoCarrierCode, ct);
            if (carrier is not null)
            {
                draft.CargoCarrierName ??= carrier.LegalTitle;
                draft.CargoCarrierTaxId ??= carrier.TaxId;
            }
        }

        var (invoice, created) = await service.CreateDraftAsync(draft, idempotencyKey, ct, new CustomerCardOptions(request.SaveCustomer, request.CustomerIsEFaturaRegistered));
        if (created)
        {
            if (invoice.OrderId is { } linkedOrderId)
            {
                await orderService.AttachInvoiceAsync(tenantId, linkedOrderId, invoice.Id, invoice.DraftNumber ?? invoice.Id.ToString("N"), actor, ct);
            }

            if (request.CreateCargoShipment
                && string.Equals(invoice.DeliveryMode, "Cargo", StringComparison.OrdinalIgnoreCase)
                && invoice.CargoShipmentId is null)
            {
                var carrierCode = string.IsNullOrWhiteSpace(invoice.CargoCarrierCode) ? "Kargonomi" : invoice.CargoCarrierCode;
                var isKargonomi = string.Equals(carrierCode, "Kargonomi", StringComparison.OrdinalIgnoreCase);
                var shipReq = new CreateCargoShipmentRequest(
                    invoice.OrderId,
                    invoice.Id,
                    carrierCode,
                    isKargonomi,
                    isKargonomi,
                    invoice.Customer.Title,
                    invoice.Customer.Phone,
                    invoice.Customer.City,
                    invoice.Customer.District ?? "Merkez",
                    string.IsNullOrWhiteSpace(invoice.Customer.FullAddress) ? invoice.Customer.City : invoice.Customer.FullAddress,
                    1m,
                    1m,
                    1);
                var createdShip = await cargoService.CreateShipmentAsync(tenantId, shipReq, actor, ct);
                var carrier = await cargoService.FindCarrierAsync(tenantId, createdShip.CarrierCode, ct);
                invoice = await service.AssignCargoMetadataAsync(
                    invoice.Id,
                    createdShip.Id,
                    createdShip.CarrierCode,
                    createdShip.CarrierName,
                    carrier?.TaxId ?? invoice.CargoCarrierTaxId,
                    createdShip.TrackingNumber,
                    ct);
            }
        }

        var view = ToView(invoice);
        return created ? CreatedAtAction(nameof(Get), new { id = invoice.Id }, view) : Ok(view);
    }

    [HttpPut("{id:guid}")]
    [HttpPost("{id:guid}/update")]
    [Authorize(Policy = Policies.InvoiceCreate)]
    public async Task<ActionResult<InvoiceView>> Update(Guid id, [FromBody] CreateInvoiceRequest request, CancellationToken ct)
    {
        var draft = request.ToDraft();
        if (!string.IsNullOrWhiteSpace(draft.CargoCarrierCode) && draft.CargoCarrierCode != "Physical")
        {
            var carrier = await cargoService.FindCarrierAsync(context.RequireTenant(), draft.CargoCarrierCode, ct);
            if (carrier is not null)
            {
                draft.CargoCarrierName ??= carrier.LegalTitle;
                draft.CargoCarrierTaxId ??= carrier.TaxId;
            }
        }

        var updated = await service.UpdateDraftAsync(id, draft, ct, new CustomerCardOptions(request.SaveCustomer, request.CustomerIsEFaturaRegistered), request.DespatchRequired.HasValue, request.ExpectedUpdatedAt);
        return Ok(ToView(updated));
    }

    private static (DocumentStatus? Status, bool OutgoingOnly) ParseStatusFilter(string? rawStatus, bool outgoingOnly)
    {
        if (string.IsNullOrWhiteSpace(rawStatus))
            return (null, outgoingOnly);

        var trimmed = rawStatus.Trim();
        if (string.Equals(trimmed, "Transmitted", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Outgoing", StringComparison.OrdinalIgnoreCase))
        {
            return (null, true);
        }

        if (Enum.TryParse<DocumentStatus>(trimmed, ignoreCase: true, out var parsed))
            return (parsed, outgoingOnly);

        throw new ValidationFailedException("INVOICE_STATUS_INVALID", $"Geçersiz fatura durum filtresi: '{trimmed}'.", []);
    }

    [HttpGet]
    public async Task<IReadOnlyList<InvoiceSummary>> List(
        [FromQuery] string? status,
        [FromQuery] bool outgoingOnly = false,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string? customerTaxId = null,
        [FromQuery] EDocumentType? documentType = null,
        [FromQuery] InvoiceTypeCode? typeCode = null,
        [FromQuery] string? q = null,
        [FromQuery] int take = 50,
        [FromQuery] int skip = 0,
        CancellationToken ct = default)
    {
        var (parsedStatus, outOnly) = ParseStatusFilter(status, outgoingOnly);
        return MaskPage(await service.ListAsync(new InvoiceQuery(parsedStatus, from, to, customerTaxId, take, skip, documentType, q, TypeCode: typeCode, OutgoingOnly: outOnly), ct)).Items;
    }

    [HttpGet("page")]
    public async Task<InvoicePage> Page(
        [FromQuery] string? status,
        [FromQuery] bool outgoingOnly = false,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string? customerTaxId = null,
        [FromQuery] EDocumentType? documentType = null,
        [FromQuery] InvoiceTypeCode? typeCode = null,
        [FromQuery] string? q = null,
        [FromQuery] int take = 50,
        [FromQuery] int skip = 0,
        CancellationToken ct = default)
    {
        var (parsedStatus, outOnly) = ParseStatusFilter(status, outgoingOnly);
        return MaskPage(await service.ListAsync(new InvoiceQuery(parsedStatus, from, to, customerTaxId, take, skip, documentType, q, TypeCode: typeCode, OutgoingOnly: outOnly), ct));
    }

    [HttpGet("export")]
    [Authorize(Policy = Policies.ReportExport)]
    public async Task<IActionResult> Export(
        [FromQuery] string format = "xlsx",
        [FromQuery] string? status = null,
        [FromQuery] bool outgoingOnly = false,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string? customerTaxId = null,
        [FromQuery] EDocumentType? documentType = null,
        [FromQuery] InvoiceTypeCode? typeCode = null,
        [FromQuery] string? q = null,
        CancellationToken ct = default)
    {
        var (parsedStatus, outOnly) = ParseStatusFilter(status, outgoingOnly);
        var query = new InvoiceQuery(parsedStatus, from, to, customerTaxId, InvoiceQuery.MaxTake, 0,
            documentType, q, TypeCode: typeCode, OutgoingOnly: outOnly);
        var page = MaskPage(await service.ListAsync(query, ct));
        ExportService.RequireSize(page.Total);
        var items = page.Items.ToList();
        while (items.Count < page.Total)
        {
            var next = MaskPage(await service.ListAsync(query with { Skip = items.Count }, ct));
            if (next.Total != page.Total || next.Items.Count == 0)
                throw new ConflictException("EXPORT_CHANGED", "Liste değişti. Dışa aktarımı yineleyin.");
            items.AddRange(next.Items);
        }
        if (items.Count != page.Total || items.Select(i => i.Id).Distinct().Count() != page.Total)
            throw new ConflictException("EXPORT_CHANGED", "Liste değişti. Dışa aktarımı yineleyin.");
        page = page with { Items = items };
        string[] headers = ["Belge No", "ETTN", "Tarih", "Belge Türü", "Tip", "Alıcı", "VKN / TCKN", "Durum", "Tutar", "Para Birimi", "Oluşturan"];
        await audit.AppendAsync(new AuditEntry("INVOICE_LIST_EXPORTED", "Invoice", format, Data: new { count = page.Items.Count }), null, ct);
        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var pdfRows = page.Items.Select(i => (IReadOnlyList<string>)
            [
                i.DocumentNumber ?? i.DraftNumber ?? "-",
                i.Ettn.ToString("D"),
                i.IssueDate.ToString("dd.MM.yyyy"),
                i.DocumentType.ToString(),
                i.TypeCode.ToString(),
                i.CustomerTitle ?? "-",
                i.CustomerTaxId,
                i.Status.ToString(),
                i.PayableAmount.ToString("N2"),
                i.Currency,
                i.CreatedBy,
            ]).ToList();
            return File(ExportService.BuildTablePdf("Fatura Listesi", $"{page.Items.Count} fatura", headers, pdfRows), "application/pdf", "faturalar.pdf");
        }

        var xlsxRows = page.Items.Select(i => (IReadOnlyList<object?>)
        [
            i.DocumentNumber ?? i.DraftNumber ?? "-",
            i.Ettn.ToString("D"),
            i.IssueDate,
            i.DocumentType.ToString(),
            i.TypeCode.ToString(),
            i.CustomerTitle ?? "-",
            i.CustomerTaxId,
            i.Status.ToString(),
            i.PayableAmount,
            i.Currency,
            i.CreatedBy,
        ]).ToList();
        return File(ExportService.BuildXlsx("Faturalar", headers, xlsxRows),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "faturalar.xlsx");
    }

    [HttpGet("{id:guid}")]
    public async Task<InvoiceView> Get(Guid id, CancellationToken ct) => ToView(await service.GetAsync(id, ct));

    [HttpGet("overview")]
    public Task<IReadOnlyList<InvoiceOverviewRow>> Overview(CancellationToken ct) => service.OverviewAsync(ct);

    [HttpGet("tasks/{task}")]
    public async Task<ActionResult<InvoicePage>> Tasks(string task, [FromQuery] int skip = 0, [FromQuery] int take = 5, CancellationToken ct = default)
    {
        var policy = task switch
        {
            "approve" => Policies.InvoiceApprove,
            "sign" => Policies.InvoiceSign,
            "send" => Policies.InvoiceTransmit,
            "draft" => Policies.InvoiceCreate,
            _ => null,
        };
        if (policy is null) return NotFound();
        if (!(await authorization.AuthorizeAsync(User, policy)).Succeeded) return Forbid();
        var excludeSelf = task == "approve" && workflow.RequireMakerChecker && !demo.IsVisitorTenant(context.TenantId) && !context.Roles.Any(workflow.SelfApprovalRoles.Contains);
        var actor = task == "draft" || excludeSelf ? context.RequireUser() : null;
        return MaskPage(await service.ListAsync(new InvoiceQuery(null, null, null, null, Math.Clamp(take, 1, 100), skip, Task: task, Actor: actor), ct));
    }

    /// <summary>Taslağın tutarlarını ve vergi sorunlarını döndürür; hiçbir kayıt oluşturmaz.</summary>
    [HttpPost("calculate")]
    [Authorize(Policy = Policies.InvoiceCreate)]
    public ActionResult<InvoiceCalculation> Calculate([FromBody] CalculateInvoiceRequest request, [FromServices] Services.Tax.TaxEngine taxes, [FromServices] IClock clock)
    {
        var draft = new CreateInvoiceRequest { TypeCode = request.TypeCode, Currency = request.Currency, ExchangeRate = request.ExchangeRate, Lines = request.Lines }.ToDraft();
        draft.IssueDate = clock.TurkeyToday;
        var issues = taxes.Calculate(draft);
        return new InvoiceCalculation(draft.Totals, draft.Lines, [.. issues.Select(i => $"{i.Code}: {i.Message}")]);
    }

    [HttpGet("{id:guid}/decision")]
    public async Task<ActionResult<DecisionView>> Decision(Guid id, CancellationToken ct)
    {
        var view = ToView(await service.GetAsync(id, ct));
        return view.Decision is null ? NotFound() : view.Decision;
    }

    [HttpGet("{id:guid}/history")]
    public async Task<IActionResult> History(Guid id, CancellationToken ct)
    {
        var (history, actions) = await service.GetHistoryAsync(id, ct);
        return Ok(new { history, actions });
    }

    [HttpPost("{id:guid}/submit")]
    [Authorize(Policy = Policies.InvoiceCreate)]
    public async Task<InvoiceView> Submit(Guid id, CancellationToken ct) => (await service.SubmitAsync(id, ct)).ToView(Mask);

    [HttpPost("{id:guid}/approve")]
    [Authorize(Policy = Policies.InvoiceApprove, AuthenticationSchemes = "Bearer")]
    public async Task<InvoiceView> Approve(Guid id, CancellationToken ct) => (await service.ApproveAsync(id, ct)).ToView(Mask);

    [HttpPost("{id:guid}/reject")]
    [Authorize(Policy = Policies.InvoiceApprove, AuthenticationSchemes = "Bearer")]
    public async Task<InvoiceView> Reject(Guid id, [FromBody] ReasonRequest request, CancellationToken ct) =>
        (await service.RejectAsync(id, request.Reason, ct)).ToView(Mask);

    [HttpPost("{id:guid}/sign")]
    [Authorize(Policy = Policies.InvoiceSign, AuthenticationSchemes = "Bearer")]
    public async Task<InvoiceView> Sign(Guid id, CancellationToken ct) => (await service.SignAsync(id, ct)).ToView(Mask);

    [HttpPost("{id:guid}/transmit")]
    [Authorize(Policy = Policies.InvoiceTransmit)]
    public async Task<InvoiceView> Transmit(Guid id, CancellationToken ct) => (await service.TransmitAsync(id, ct)).ToView(Mask);

    [HttpPost("{id:guid}/refresh-status")]
    [Authorize(Policy = Policies.InvoiceTransmit)]
    public async Task<InvoiceView> RefreshStatus(Guid id, CancellationToken ct) => (await service.RefreshStatusAsync(id, ct)).ToView(Mask);

    [HttpPost("{id:guid}/retry")]
    [Authorize(Policy = Policies.InvoiceTransmit)]
    public async Task<InvoiceView> Retry(Guid id, CancellationToken ct) => (await service.RetryAsync(id, ct)).ToView(Mask);

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = Policies.InvoiceCancel)]
    public async Task<InvoiceView> Cancel(Guid id, [FromBody] ReasonRequest request, CancellationToken ct) =>
        (await service.CancelAsync(id, request.Reason, ct)).ToView(Mask);

    [HttpPost("{id:guid}/objection")]
    [Authorize(Policy = Policies.InvoiceCancel)]
    public async Task<InvoiceView> Objection(Guid id, [FromBody] ObjectionRequest request, CancellationToken ct) =>
        (await service.ObjectAsync(id, request.Method, request.ReferenceNumber, request.NotificationDate, request.Reason, ct)).ToView(Mask);

    /// <summary>Resmî GİB portalında elle düzenlenip imzalanan belgenin XML/ZIP dosyasını onaylı faturaya bağlar.</summary>
    [HttpPost("{id:guid}/portal-document")]
    [Authorize(Policy = Policies.GibPortal, AuthenticationSchemes = "Bearer")]
    [RequestSizeLimit(PortalDocumentImportService.MaxUploadBytes + 64 * 1024)]
    public async Task<InvoiceView> ImportPortalDocument(Guid id, IFormFile file, [FromServices] PortalDocumentImportService importer, CancellationToken ct)
    {
        if (file is null || file.Length is 0 or > PortalDocumentImportService.MaxUploadBytes)
        {
            throw new ValidationFailedException("INCOMING_SIZE", "Dosya boş veya 10 MB sınırını aşıyor.", []);
        }

        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        return (await importer.ImportAsync(id, buffer.ToArray(), ct)).ToView(Mask);
    }

    /// <summary>Önceki sürümde portalda açılmış, imzalanmamış taslak bağını kaldırır. Portaldaki taslağa dokunmaz.</summary>
    [HttpPost("{id:guid}/portal-document/release")]
    [Authorize(Policy = Policies.GibPortal, AuthenticationSchemes = "Bearer")]
    public async Task<InvoiceView> ReleasePortalDraft(Guid id, [FromBody] ReasonRequest request, CancellationToken ct)
    {
        var invoice = await service.GetAsync(id, ct);
        if (invoice.IssuanceChannel != IssuanceChannel.GibPortal || invoice.PortalApprovalPending || invoice.PortalSignatureRequested)
        {
            throw new ConflictException("GIB_PORTAL_RECONCILIATION", "Bu belge portalda imzalanmış olabilir. Portaldan imzalı XML'i indirip içe aktarın.");
        }

        return (await service.AbortExternalIssuanceAsync(id, request.Reason, ct)).ToView(Mask);
    }

    [HttpGet("{id:guid}/ubl")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    public async Task<IActionResult> Ubl(Guid id, CancellationToken ct)
    {
        var invoice = await service.GetAsync(id, ct);
        var (bytes, _) = await service.GetBestXmlAsync(invoice, ct);
        return File(bytes, "application/xml", $"{Services.Messaging.InvoiceDocumentService.FileBaseName(invoice)}.xml");
    }

    [HttpGet("{id:guid}/html")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    public async Task<IActionResult> Html(Guid id, CancellationToken ct)
    {
        var invoice = await service.GetAsync(id, ct);
        var html = await documents.RenderDeliveryHtmlAsync(invoice, publicView: false, token: null, ct);
        return File(System.Text.Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8",
            $"{Services.Messaging.InvoiceDocumentService.FileBaseName(invoice)}.html");
    }

    [HttpGet("{id:guid}/qr")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    public async Task<IActionResult> Qr(Guid id, CancellationToken ct) => File(await service.GetQrPngAsync(id, ct), "image/png");

    [HttpGet("{id:guid}/evidence")]
    [Authorize(Policy = Policies.AuditRead)]
    public async Task<IActionResult> Evidence(Guid id, CancellationToken ct) => Ok(await service.GetEvidenceAsync(id, ct));

    [HttpGet("{id:guid}/evidence/verify")]
    [Authorize(Policy = Policies.AuditRead)]
    public async Task<IActionResult> VerifyEvidence(Guid id, CancellationToken ct) => Ok(await service.VerifyEvidenceAsync(id, ct));
}
