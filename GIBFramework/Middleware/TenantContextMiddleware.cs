using GIBFramework.Base.Extensions;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.Tenancy;
using GIBFramework.Services.Security;

namespace GIBFramework.Middleware;

public sealed class TenantContextMiddleware(RequestDelegate next, IpAccessPolicy ipAccess, SecurityShieldService shield, AppOptions appOptions)
{
    public async Task InvokeAsync(HttpContext context, RequestTenantContext tenant, ITenantRepository tenants)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tenant);

        if (context.User.Identity?.IsAuthenticated == true)
        {
            var tenantId = context.User.GetTenantId();
            var exemptPublic = (appOptions.ExemptPublicInvoiceFromIpList || shield.GetSettings().AllowPublicInvoiceLinksInOnlyLocal)
                && context.Request.Path.StartsWithSegments("/f", StringComparison.OrdinalIgnoreCase);
            if (!exemptPublic && tenantId is { } ownTenant && !ipAccess.Allows(context.Connection.RemoteIpAddress, ownTenant))
            {
                context.Items["IpAccessRejected"] = true;
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { code = "TENANT_IP_ACCESS_DENIED", title = "Bu IP adresinden firmanızın paneline erişilemez." });
                return;
            }
            if (context.User.IsInRole(Roles.PlatformSuperAdmin)
                && !context.Request.Path.StartsWithSegments("/v3/api/settings/ip-access", StringComparison.OrdinalIgnoreCase)
                && !context.Request.Path.StartsWithSegments("/v3/api/backups", StringComparison.OrdinalIgnoreCase)
                && context.Request.Headers.TryGetValue(GibFrameworkHeaders.TenantId, out var value))
            {
                if (!Guid.TryParse(value.ToString(), out var overrideId) || overrideId == Guid.Empty)
                {
                    throw new ValidationFailedException("TENANT_OVERRIDE", "Firma kimliği geçersiz.", []);
                }
                if (!await tenants.IsActiveAsync(overrideId, context.RequestAborted))
                {
                    throw new NotFoundException("Etkin firma bulunamadı.");
                }
                tenantId = overrideId;
            }

            tenant.SetUser(
                tenantId,
                context.User.GetUserId(),
                context.Connection.RemoteIpAddress?.ToString(),
                context.Request.Headers.UserAgent.ToString(),
                context.Items[CorrelationIdMiddleware.ItemKey] as string,
                [.. context.User.FindAll(GibFrameworkClaims.Role).Select(c => c.Value)]);
        }

        await next(context);
    }
}
