using GIBFramework.Models.Audit;
using GIBFramework.Services.EArchive;
using GIBFramework.Services.Invoices;
using GIBFramework.Services.Signing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GIBFramework.Controllers;

public sealed record CreateEArchiveReportRequest(DateOnly Date);

/// <summary>Rapor görünümü; bağlantı ayrıntısından yalnız ortam gösterilir.</summary>
public sealed record EArchiveReportView(Guid Id, DateOnly PeriodDate, int SectionNo, DateOnly Deadline, string Status, string Environment, int InvoiceCount, int CancellationCount,
    int ObjectionCount, string? PackageSha256, DateTimeOffset? SignedAt, DateTimeOffset? SentAt, DateTimeOffset? CompletedAt, int? GibCode, string? GibMessage, string? LastError,
    DateTimeOffset? NextAttemptAt, string CreatedBy, DateTimeOffset CreatedAt)
{
    public static EArchiveReportView From(EArchiveReport r) => new(r.Id, r.PeriodDate, r.SectionNo, r.Deadline, r.Status.ToString(), r.Connection.Environment.ToString(), r.InvoiceCount,
        r.CancellationCount, r.ObjectionCount, r.PackageSha256, r.SignedAt, r.SentAt, r.CompletedAt, r.GibCode, r.GibMessage, r.LastError, r.NextAttemptAt, r.CreatedBy, r.CreatedAt);
}

[ApiController]
[Route("v3/api/earsiv-reports")]
[Authorize(Policy = Policies.InvoiceRead)]
public sealed class EArchiveReportsController(EArchiveReportService service, ITenantContext context) : ControllerBase
{
    private Guid Tenant => context.RequireTenant();

    private Actor Actor => new(context.RequireUser(), false);

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] EArchiveReportStatus? status, [FromQuery] Guid? invoiceId, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        var result = await service.ListAsync(Tenant, status, invoiceId, page, pageSize, ct);
        return Ok(new { items = result.Items.Select(EArchiveReportView.From), result.Total, result.Page, result.PageSize });
    }

    /// <summary>Rapora yazılmamış günler, son gönderim tarihleri ve raporlamanın kapalıysa nedeni.</summary>
    [HttpGet("pending")]
    public async Task<ActionResult<EArchiveOverview>> Pending(CancellationToken ct) => Ok(await service.OverviewAsync(Tenant, ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        Ok(new { report = EArchiveReportView.From(await service.GetAsync(Tenant, id, ct)), items = await service.ItemsAsync(Tenant, id, ct) });

    [HttpGet("{id:guid}/xml")]
    [Authorize(Policy = Policies.InvoiceFullDocument)]
    public async Task<IActionResult> Xml(Guid id, CancellationToken ct) => File(await service.ReadXmlAsync(Tenant, id, ct), "application/xml", id.ToString("D") + ".xml");

    [HttpPost]
    [Authorize(Policy = Policies.InvoiceTransmit)]
    public async Task<IActionResult> Create([FromBody] CreateEArchiveReportRequest request, CancellationToken ct) =>
        Ok((await service.CreateAsync(Tenant, request.Date, Actor, ct)).Select(EArchiveReportView.From));

    /// <summary>Raporu ilerletir: imzasızsa imzalar, hazırsa gönderir, gönderildiyse GİB'deki durumunu sorar.</summary>
    [HttpPost("{id:guid}/advance")]
    [Authorize(Policy = Policies.InvoiceTransmit)]
    public async Task<IActionResult> Advance(Guid id, CancellationToken ct) => Ok(EArchiveReportView.From(await service.AdvanceAsync(Tenant, id, Actor, ct)));

    [HttpPost("{id:guid}/discard")]
    [Authorize(Policy = Policies.InvoiceTransmit)]
    public async Task<IActionResult> Discard(Guid id, CancellationToken ct) => Ok(EArchiveReportView.From(await service.DiscardAsync(Tenant, id, Actor, ct)));
}

/// <summary>Sunucu genelindeki zaman damgası hizmeti ayarı.</summary>
[ApiController]
[Route("v3/api/settings/timestamp")]
[Authorize(Policy = Policies.PlatformAdmin, AuthenticationSchemes = "Bearer")]
public sealed class TimestampSettingsController(TimestampSettingsStore store, IAuditTrail audit) : ControllerBase
{
    [HttpGet]
    public TimestampSettingsView Get() => store.View();

    [HttpPut]
    [HttpPost("update")]
    public async Task<ActionResult<TimestampSettingsView>> Put([FromBody] SaveTimestampSettingsRequest request, CancellationToken ct)
    {
        var saved = store.Save(request);
        await audit.AppendActorAsync(Guid.Empty, new AuditEntry("TIMESTAMP_SETTINGS_UPDATED", "Settings", "timestamp", Data: saved), ct);
        return Ok(saved);
    }

    /// <summary>Hizmetten deneme amaçlı bir zaman damgası alır; ücretli hesapta bir kontör harcar.</summary>
    [HttpPost("test")]
    public async Task<IActionResult> Test([FromServices] ITimestampService timestamps, CancellationToken ct)
    {
        var token = await timestamps.StampAsync(System.Security.Cryptography.SHA256.HashData("GIB Framework zaman damgası denemesi"u8), ct);
        return Ok(new { time = token.TokenInfo.Timestamp, authority = token.AsSignedCms().SignerInfos[0].Certificate?.Subject });
    }
}
