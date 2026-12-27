using GIBFramework.Models.Common;
using GIBFramework.Services.Providers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/gib-connections")]
[Route("v3/api/provider-profiles")]
[Authorize(Policy = Policies.IntegrationManage)]
public sealed class ProviderProfilesController(ProviderProfileService service) : ControllerBase
{
    [HttpGet("catalog")]
    [Authorize]
    public ActionResult<IReadOnlyList<ProviderCapabilities>> Catalog() => Ok(ProviderProfileService.Catalog);

    /// <summary>İnsan kullanımı için resmî GİB portal adresleri. Uygulama bu adreslere istek göndermez.</summary>
    [HttpGet("official-portals")]
    [Authorize]
    public IActionResult OfficialPortals([FromServices] Infrastructure.GibPortal.PortalAutomationPolicy policy) => Ok(new
    {
        automationAllowed = policy.Allowed,
        explanation = Infrastructure.GibPortal.PortalAutomationPolicy.Explanation,
        portals = Infrastructure.GibPortal.PortalAutomationPolicy.OfficialPortals,
    });

    [HttpGet]
    [Authorize(Policy = Policies.InvoiceRead)]
    public async Task<ActionResult<IReadOnlyList<ApiProviderProfileView>>> List(CancellationToken ct) =>
        Ok(await service.ListAsync(ct));

    [HttpGet("{id:guid}")]
    [Authorize(Policy = Policies.InvoiceRead)]
    public async Task<ActionResult<ApiProviderProfileView>> Get(Guid id, CancellationToken ct) =>
        Ok(await service.GetAsync(id, ct));

    [HttpPost]
    public async Task<ActionResult<ApiProviderProfileView>> Create([FromBody] SaveApiProviderProfileRequest request, CancellationToken ct)
    {
        var created = await service.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [HttpPost("{id:guid}/update")]
    public async Task<ActionResult<ApiProviderProfileView>> Update(Guid id, [FromBody] SaveApiProviderProfileRequest request, CancellationToken ct) =>
        Ok(await service.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await service.DeleteAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/set-default")]
    public async Task<ActionResult<ApiProviderProfileView>> SetDefault(Guid id, CancellationToken ct) =>
        Ok(await service.SetDefaultAsync(id, ct));

    [HttpPost("{id:guid}/test")]
    public async Task<ActionResult<ProviderProfileTestResult>> Test(Guid id, CancellationToken ct) =>
        Ok(await service.TestConnectionAsync(id, ct));
}

[ApiController]
[Route("v3/api/system/error-catalog")]
[Authorize]
public sealed class ErrorCatalogController : ControllerBase
{
    [HttpGet]
    public ActionResult<IReadOnlyList<ErrorCatalogEntry>> List() => Ok(ErrorCatalog.All);
}
