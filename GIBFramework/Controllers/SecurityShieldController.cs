using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GIBFramework.Base.Extensions;
using GIBFramework.Middleware;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Security;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/security/shield")]
[Authorize(Policy = Policies.SecurityManage)]
public sealed class SecurityShieldController(
    SecurityShieldService shield,
    IpAccessPolicy ipAccess,
    AppOptions appOptions,
    IAuditTrail audit,
    ITenantContext context) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        await shield.EnsureLoadedAsync(ct);
        var caller = HttpContext.Connection.RemoteIpAddress;
        return Ok(new
        {
            settings = shield.GetSettings(),
            callerIp = IpAccessPolicy.FormatAddress(caller),
            callerIsLocal = shield.IsLocalOrLan(caller, false),
            callerIsLoopback = shield.IsLocalOrLan(caller, true),
            callerAllowedByIpList = ipAccess.IsExplicitlyAllowed(caller),
            platformIpAccessEnabled = ipAccess.GetSettings(null).Enabled,
            exemptPublicInvoiceFromIpList = appOptions.ExemptPublicInvoiceFromIpList,
            bans = await shield.ListBansAsync(ct),
        });
    }

    [HttpPut]
    [HttpPost("update")]
    [Authorize(Policy = Policies.IpAccessManage)]
    public async Task<IActionResult> Save([FromBody] SecurityShieldSettings request, CancellationToken ct)
    {
        var ip = HttpContext.Connection.RemoteIpAddress;
        var saved = shield.SaveSettings(request, ip, ipAccess.IsExplicitlyAllowed(ip));
        await audit.AppendActorAsync(context.TenantId ?? Guid.Empty,
            new AuditEntry("SECURITY_SHIELD_UPDATED", "Security", "shield", Data: saved), ct);
        return Ok(saved);
    }

    [HttpPost("bans")]
    [Authorize(Policy = Policies.IpAccessManage)]
    public async Task<IActionResult> Ban([FromBody] BanIpRequest request, CancellationToken ct)
    {
        var record = await shield.BanAsync(
            request.IpAddress,
            string.IsNullOrWhiteSpace(request.Reason) ? "Yönetici tarafından engellendi." : request.Reason,
            string.IsNullOrWhiteSpace(request.Category) ? "Manual" : request.Category,
            request.IsPermanent,
            request.DurationMinutes,
            null,
            null,
            context.RequireUser(),
            ct,
            HttpContext.Connection.RemoteIpAddress);
        await audit.AppendActorAsync(context.TenantId ?? Guid.Empty,
            new AuditEntry("IP_BANNED_MANUAL", "Security", record.IpAddress, Data: record), ct);
        return Ok(record);
    }

    public sealed record UnbanRequest(string IpAddress);

    [HttpPost("bans/remove")]
    [Authorize(Policy = Policies.IpAccessManage)]
    public async Task<IActionResult> Unban([FromBody] UnbanRequest request, CancellationToken ct)
    {
        var ok = await shield.UnbanAsync(request.IpAddress, ct);
        if (ok)
        {
            await audit.AppendActorAsync(context.TenantId ?? Guid.Empty,
                new AuditEntry("IP_UNBANNED", "Security", request.IpAddress), ct);
        }
        return Ok(new { removed = ok });
    }
}
