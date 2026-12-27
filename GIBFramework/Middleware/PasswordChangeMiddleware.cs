using GIBFramework.Services.Auth;

namespace GIBFramework.Middleware;

public sealed class PasswordChangeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, SecurityPolicyService policies)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(policies);
        var path = context.Request.Path;
        var guarded = path.StartsWithSegments("/v3/api", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWithSegments("/v3/api/auth", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWithSegments("/v3/api/announcements/active", StringComparison.OrdinalIgnoreCase);

        if (guarded && context.User.HasClaim(TokenService.PasswordChangeClaim, "true"))
        {
            await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden, "PASSWORD_CHANGE_REQUIRED", "Devam etmeden önce şifrenizi değiştirmelisiniz.");
            return;
        }

        if (guarded && await MfaMissingAsync(context, policies))
        {
            await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden, "MFA_REQUIRED", "Firma güvenlik politikası gereği iki adımlı doğrulamayı etkinleştirmelisiniz.");
            return;
        }

        await next(context);
    }

    public static async Task<bool> MfaMissingAsync(HttpContext context, SecurityPolicyService policies)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(policies);
        var method = context.User.FindFirst(TokenService.AuthMethodClaim)?.Value;
        if (method != "pwd"
            || !Guid.TryParse(context.User.FindFirst(GibFrameworkClaims.TenantId)?.Value, out var tenantId))
        {
            return false;
        }

        return (await policies.GetAsync(tenantId, context.RequestAborted)).RequireTotp;
    }
}
