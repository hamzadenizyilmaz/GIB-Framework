using System.Globalization;
using GIBFramework.Services.Auth;
using Microsoft.AspNetCore.Mvc.Filters;

namespace GIBFramework.Middleware;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireRecentAuthAttribute : Attribute, IAuthorizationFilter
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var now = context.HttpContext.RequestServices.GetRequiredService<IClock>().UtcNow;
        var claim = context.HttpContext.User.FindFirst(TokenService.AuthTimeClaim)?.Value;
        if (!long.TryParse(claim, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || now - DateTimeOffset.FromUnixTimeSeconds(seconds) > MaxAge)
        {
            context.Result = ApiProblem.Result(context.HttpContext, StatusCodes.Status403Forbidden, "REAUTH_REQUIRED", "Bu işlem için şifrenizi yeniden girmelisiniz.");
        }
    }
}
