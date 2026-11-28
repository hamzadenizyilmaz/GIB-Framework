using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Documents;
using GIBFramework.Services.Reports;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/reports")]
[Authorize(Policy = Policies.ReportRead)]
public sealed class ReportsController(ReportService reports, IAuditTrail audit, ITenantContext context) : ControllerBase
{
    [HttpGet("{key}")]
    public async Task<IActionResult> Run(string key, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        Ok(await reports.BuildAsync(context.RequireTenant(), key, from, to, ct));

    [HttpGet("{key}/export")]
    [Authorize(Policy = Policies.ReportExport)]
    public async Task<IActionResult> Export(string key, [FromQuery] string format = "xlsx", [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null, CancellationToken ct = default)
    {
        var result = await reports.BuildAsync(context.RequireTenant(), key, from, to, ct);
        await audit.AppendAsync(new AuditEntry("REPORT_EXPORTED", "Report", key, Data: new { format, rows = result.Rows.Count }), null, ct);

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var pdfRows = result.Rows.Select(r => (IReadOnlyList<string>)[.. r.Select(v => v?.ToString() ?? "-")]).ToList();
            return File(ExportService.BuildTablePdf(result.Title, result.Subtitle, result.Columns, pdfRows),
                "application/pdf", $"rapor-{result.Key}.pdf");
        }

        return File(ExportService.BuildXlsx(result.Title, result.Columns, result.Rows),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"rapor-{result.Key}.xlsx");
    }
}
