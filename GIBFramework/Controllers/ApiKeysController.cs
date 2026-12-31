using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GIBFramework.Middleware;
using GIBFramework.Services.Auth;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/api-keys")]
[Authorize(Policy = Policies.ApiKeyManage)]
public sealed class ApiKeysController(ApiKeyService keys) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<ApiKeyInfo>> List(CancellationToken ct) => await keys.ListAsync(ct);

    [HttpGet("roles")]
    public IReadOnlyList<string> Roles() => ApiKeyService.AssignableRoles;

    [HttpPost]
    [RequireRecentAuth]
    public async Task<ActionResult<CreatedApiKey>> Create([FromBody] CreateApiKeyRequest request, CancellationToken ct) =>
        Ok(await keys.CreateAsync(request, ct));

    [HttpDelete("{id:guid}")]
    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct) =>
        await keys.RevokeAsync(id, ct) ? NoContent() : NotFound();
}
