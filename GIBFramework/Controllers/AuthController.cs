using GIBFramework.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using GIBFramework.DTOs;
using GIBFramework.Services.Auth;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/auth")]
[Infrastructure.Background.AllowDuringMaintenance]
public sealed class AuthController(AuthService auth) : ControllerBase
{
    public const string LoginRateLimitPolicy = "login";
    public const string PanelCookie = "__Host-gibframework-session";
    public const string PanelHeader = "X-GibFramework-Panel";

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var result = await auth.LoginAsync(request.UserCode, request.Password, request.TotpCode, HttpContext.Connection.RemoteIpAddress, ct);
        return result.Outcome switch
        {
            LoginOutcome.Success => LoginSuccess(result),
            LoginOutcome.TotpRequired => Problem(StatusCodes.Status401Unauthorized, "TOTP_REQUIRED", "İki adımlı doğrulama kodu gerekli."),
            LoginOutcome.LockedOut => Problem(StatusCodes.Status423Locked, "ACCOUNT_LOCKED", "Hesap geçici olarak kilitlendi. Lütfen daha sonra tekrar deneyin."),
            _ => Problem(StatusCodes.Status401Unauthorized, "INVALID_CREDENTIALS", "Kullanıcı kodu veya şifre hatalı."),
        };
    }

    [HttpGet("demo")]
    [AllowAnonymous]
    public async Task<IActionResult> Demo(CancellationToken ct) => Ok(new { enabled = await auth.VisitorLoginAvailableAsync(ct) });

    [HttpPost("demo")]
    [AllowAnonymous]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> DemoLogin(CancellationToken ct) =>
        LoginSuccess(await auth.LoginVisitorAsync(HttpContext.Connection.RemoteIpAddress, ct));

    private IActionResult LoginSuccess(LoginResult result)
    {
        var token = result.Token!;
        if (Request.Headers[PanelHeader].ToString() != "1")
            return Ok(new LoginResponse(token.AccessToken, "Bearer", token.ExpiresAt, result.User!));

        AppendPanelCookie(token);
        return Ok(new { token.ExpiresAt, result.User });
    }

    private void AppendPanelCookie(IssuedToken token)
    {
        var cookie = PanelCookieOptions();
        cookie.Expires = token.ExpiresAt;
        Response.Cookies.Append(PanelCookie, token.AccessToken, cookie);
    }

    [HttpPost("reauthenticate")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> Reauthenticate([FromBody] ReauthenticateRequest request, CancellationToken ct)
    {
        var sessionEnd = DateTimeOffset.FromUnixTimeSeconds(long.Parse(User.FindFirst("exp")!.Value, System.Globalization.CultureInfo.InvariantCulture));
        var token = await auth.RenewAsync(request.Password, request.TotpCode, sessionEnd, ct);
        if (Request.Headers[PanelHeader].ToString() != "1")
            return Ok(new { token.AccessToken, tokenType = "Bearer", token.ExpiresAt });

        AppendPanelCookie(token);
        return Ok(new { token.ExpiresAt });
    }

    private static CookieOptions PanelCookieOptions() =>
        new() { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true };

    [HttpGet("me")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    public async Task<IActionResult> Me(CancellationToken ct) => Ok(await auth.MeAsync(ct));

    [HttpGet("permissions")]
    [Authorize]
    [ProducesResponseType<PermissionsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Permissions(
        [FromServices] IAuthorizationService authorization,
        [FromServices] ITenantContext tenant,
        [FromServices] WorkflowOptions workflow,
        [FromServices] DemoOptions demo,
        [FromServices] Infrastructure.Providers.ProviderRegistry providers,
        [FromServices] Infrastructure.GibPortal.PortalAutomationPolicy portal,
        [FromServices] SecurityPolicyService securityPolicies)
    {
        var granted = new List<string>();
        foreach (var policy in Policies.Map.Keys)
        {
            if ((await authorization.AuthorizeAsync(User, policy)).Succeeded)
            {
                granted.Add(policy);
            }
        }

        var idle = Guid.TryParse(User.FindFirst(GibFrameworkClaims.TenantId)?.Value, out var ownTenant)
            ? (await securityPolicies.GetAsync(ownTenant, HttpContext.RequestAborted)).IdleLogoutMinutes
            : 0;

        return Ok(new PermissionsResponse(
            tenant.UserId ?? string.Empty,
            User.Identity?.Name,
            tenant.TenantId,
            [.. User.FindAll(GibFrameworkClaims.Role).Select(c => c.Value)],
            granted,
            User.HasClaim(TokenService.PasswordChangeClaim, "true"),
            workflow.RequireMakerChecker && !demo.IsVisitorTenant(tenant.TenantId),
            [.. workflow.SelfApprovalRoles.Distinct(StringComparer.Ordinal)],
            await Middleware.PasswordChangeMiddleware.MfaMissingAsync(HttpContext, securityPolicies, demo),
            idle,
            providers.IntegratorAvailable,
            portal.Allowed));
    }

    [HttpPost("change-password")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(request.CurrentPassword, request.NewPassword, ct);
        return NoContent();
    }

    [HttpPost("logout")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    public async Task<IActionResult> Logout(
        [FromServices] Services.Signing.WebSigningSessionStore signingSessions,
        [FromServices] ITenantContext tenantContext,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(tenantContext.UserId))
        {
            signingSessions.DisconnectUser(tenantContext.UserId);
        }

        await auth.LogoutEverywhereAsync(ct);
        if (Request.Headers[PanelHeader].ToString() == "1")
            Response.Cookies.Delete(PanelCookie, PanelCookieOptions());
        return NoContent();
    }

    [HttpPost("totp/setup")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> TotpSetup([FromBody] TotpSetupRequest request, CancellationToken ct)
    {
        var setup = await auth.BeginTotpSetupAsync(request.Password, ct);
        return Ok(new { setup.Secret, setup.OtpAuthUri, qrPngBase64 = Convert.ToBase64String(setup.QrPng) });
    }

    [HttpPost("totp/enable")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    public async Task<IActionResult> TotpEnable([FromBody] TotpCodeRequest request, CancellationToken ct)
    {
        return Ok(new { recoveryCodes = await auth.EnableTotpAsync(request.Code, ct) });
    }

    [HttpPost("totp/recovery-codes")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> TotpRecoveryCodes([FromBody] ReauthenticateRequest request, CancellationToken ct) =>
        Ok(new { recoveryCodes = await auth.RenewRecoveryCodesAsync(request.Password, request.TotpCode, ct) });

    [HttpPost("totp/reset")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> TotpReset([FromBody] ReauthenticateRequest request, CancellationToken ct)
    {
        await auth.ResetOwnTotpAsync(request.Password, request.TotpCode, ct);
        return NoContent();
    }

    private ObjectResult Problem(int status, string code, string title) => ApiProblem.Result(HttpContext, status, code, title);
}

[ApiController]
[Route("v3/api/users")]
[Authorize(Policy = Policies.UserManage, AuthenticationSchemes = "Bearer")]
public sealed class UsersController(UserAdminService users) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid? tenantId, CancellationToken ct) => Ok(await users.ListAsync(tenantId, ct));

    [HttpPost]
    [RequireRecentAuth]
    public async Task<IActionResult> Create([FromBody] CreateUserRequest request, CancellationToken ct)
    {
        var (user, notification) = await users.CreateAsync(
            new CreateUserCommand(request.UserCode, request.DisplayName, request.Email, request.TenantId, request.Roles, request.InitialPassword, request.Phone),
            request.SendCredentials ?? [],
            ct);
        return StatusCode(StatusCodes.Status201Created, new { user, notification });
    }

    [HttpPatch("{id:guid}")]
    [HttpPost("{id:guid}/update")]
    [RequireRecentAuth]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateUserRequest request, CancellationToken ct) =>
        Ok(await users.UpdateAsync(id, new UserChanges(request.Roles, request.IsActive, request.DisplayName, request.Email, request.Phone), ct));

    [HttpDelete("{id:guid}")]
    [HttpPost("{id:guid}/delete")]
    [RequireRecentAuth]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await users.UpdateAsync(id, new UserChanges(null, false, null, null, null), ct, removeAccess: true);
        return NoContent();
    }

    [HttpPost("{id:guid}/reset-totp")]
    [RequireRecentAuth]
    public async Task<IActionResult> ResetTotp(Guid id, CancellationToken ct) => Ok(await users.ResetTotpAsync(id, ct));

    [HttpPost("{id:guid}/reset-password")]
    [RequireRecentAuth]
    public async Task<IActionResult> ResetPassword(Guid id, [FromBody] ResetPasswordRequest request, CancellationToken ct) =>
        Ok(new { notification = await users.ResetPasswordAsync(id, request.TemporaryPassword, request.Send ?? [], ct) });
}
