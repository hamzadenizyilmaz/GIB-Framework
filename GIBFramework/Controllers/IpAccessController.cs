using GIBFramework.Base.Extensions;
using GIBFramework.Middleware;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/settings/ip-access")]
[Authorize(Policy = Policies.IpAccessManage, AuthenticationSchemes = "Bearer")]
public sealed class IpAccessController(
    IpAccessPolicy policy,
    SecurityShieldService shield,
    AppOptions appOptions,
    IAuditTrail audit,
    ITenantContext tenant) : ControllerBase
{
    private Guid? Scope => User.IsInRole(Roles.PlatformSuperAdmin) ? null : tenant.RequireTenant();

    [HttpGet]
    public IActionResult Get()
    {
        var scope = Scope;
        return ResponseFor(scope, policy.GetSettings(scope));
    }

    [HttpPut]
    [HttpPost("update")]
    [RequireRecentAuth]
    public async Task<IActionResult> Put(IpAccessSettings payload, CancellationToken ct)
    {
        var scope = Scope;
        IpAccessSettings saved;
        try
        {
            saved = policy.Save(scope, payload, HttpContext.Connection.RemoteIpAddress);
        }
        catch (InvalidOperationException error)
        {
            var code = error.Message.Contains("mevcut IP", StringComparison.OrdinalIgnoreCase)
                ? "IP_ACCESS_SELF_LOCKOUT"
                : "IP_ACCESS_INVALID";
            throw new ValidationFailedException(code, error.Message, []);
        }

        await audit.AppendActorAsync(scope ?? Guid.Empty, new AuditEntry("IP_ACCESS_UPDATED", "Settings", "ip-access", Data: saved), ct);
        return ResponseFor(scope, saved);
    }

    private IActionResult ResponseFor(Guid? scope, IpAccessSettings settings)
    {
        var caller = HttpContext.Connection.RemoteIpAddress;
        var shieldSettings = shield.GetSettings();
        return Ok(new
        {
            settings.Enabled,
            settings.Allow,
            settings.Deny,
            scope = scope.HasValue ? "Tenant" : "Platform",
            clientIp = IpAccessPolicy.FormatAddress(caller),
            callerInAllowList = policy.IsExplicitlyAllowed(caller, scope),
            platformIpAccessEnabled = policy.GetSettings(null).Enabled,
            onlyLocalMode = shieldSettings.OnlyLocalMode,
            exemptPublicInvoiceLinks = appOptions.ExemptPublicInvoiceFromIpList || shieldSettings.AllowPublicInvoiceLinksInOnlyLocal,
        });
    }
}
