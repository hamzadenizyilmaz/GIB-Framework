using Microsoft.AspNetCore.DataProtection;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using GIBFramework.DAL.Identity;
using GIBFramework.DAL.Tenants;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Identity;
using GIBFramework.Services.Qr;

namespace GIBFramework.Services.Auth;

public enum LoginOutcome
{
    Success,
    InvalidCredentials,
    LockedOut,
    TotpRequired,
}

public sealed record LoginResult(LoginOutcome Outcome, IssuedToken? Token, UserView? User, DateTimeOffset? LockedUntil);

public sealed record TotpSetup(string Secret, string OtpAuthUri, byte[] QrPng);

public sealed class AuthService(
    IUserRepository users,
    ITenantRepository tenants,
    TokenService tokens,
    IPasswordHasher<UserAccount> hasher,
    IDataProtectionProvider dataProtection,
    QrCodeService qr,
    IAuditTrail audit,
    SecurityPolicyService policies,
    Messaging.UserNotifier notifier,
    ITenantContext context,
    IHostEnvironment environment,
    Middleware.IpAccessPolicy ipAccess,
    DemoDataSeeder demo,
    IClock clock)
{
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan VisitorSession = TimeSpan.FromHours(2);
    private static readonly UserAccount Dummy = new() { UserCode = "dummy" };

    private static readonly Lazy<string> DummyHash = new(() => new PasswordHasher<UserAccount>().HashPassword(Dummy, Guid.NewGuid().ToString()));
    private readonly IDataProtector _totpProtector = dataProtection.CreateProtector("GIBFramework.Totp.v1");

    public Task<LoginResult> LoginAsync(string userCode, string password, string? totpCode, IPAddress? address, CancellationToken ct) =>
        WithFreshUserAsync(() => TryLoginAsync(userCode, password, totpCode, address, ct), ct);

    private static async Task<T> WithFreshUserAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action();
            }
            catch (ConflictException e) when (e.Code == "USER_CONCURRENCY" && attempt < 8)
            {
                await Task.Delay(Random.Shared.Next(10, 40 * attempt), ct);
            }
        }
    }

    private async Task<LoginResult> TryLoginAsync(string userCode, string password, string? totpCode, IPAddress? address, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var user = await users.FindByCodeAsync(userCode, ct);
        if (user is null || !user.IsActive)
        {
            _ = hasher.VerifyHashedPassword(Dummy, DummyHash.Value, password ?? string.Empty);
            await AuditAsync(user, "AUTH_LOGIN_FAILED", userCode, "Failure", "Kullanıcı yok veya pasif", ct);
            return new LoginResult(LoginOutcome.InvalidCredentials, null, null, null);
        }

        if (user.TenantId is { } tenantId)
        {
            var tenant = await tenants.GetAsync(tenantId, ct);
            if (tenant is not { IsActive: true } || (!DemoDataSeeder.IsDemoHost(environment) && tenant.Profile.TaxId == DemoDataSeeder.TenantTaxId))
            {
                _ = hasher.VerifyHashedPassword(Dummy, DummyHash.Value, password ?? string.Empty);
                await AuditAsync(user, "AUTH_LOGIN_FAILED", user.UserCode, "Failure", "Firma bu ortamda oturum açamaz.", ct);
                return new LoginResult(LoginOutcome.InvalidCredentials, null, null, null);
            }
        }

        var verification = hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? string.Empty);
        if (user.IsLockedOut(now))
        {
            await AuditAsync(user, "AUTH_LOGIN_LOCKED", user.UserCode, "Failure", "Hesap kilitli", ct);
            return verification == PasswordVerificationResult.Failed
                ? new LoginResult(LoginOutcome.InvalidCredentials, null, null, null)
                : new LoginResult(LoginOutcome.LockedOut, null, null, user.LockoutUntil);
        }

        if (verification == PasswordVerificationResult.Failed)
        {
            return await FailAsync(user, "Hatalı şifre", ct);
        }

        var recoveryUsed = false;
        if (user.TotpEnabled)
        {
            if (string.IsNullOrWhiteSpace(totpCode))
            {
                return new LoginResult(LoginOutcome.TotpRequired, null, null, null);
            }

            var factor = VerifySecondFactor(user, totpCode, now);
            if (factor == SecondFactor.Rejected)
            {
                return await FailAsync(user, "Hatalı doğrulama kodu", ct, passwordVerified: true);
            }

            recoveryUsed = factor == SecondFactor.RecoveryCode;
        }

        if (user.TenantId is { } scope && !ipAccess.Allows(address, scope))
        {
            await AuditAsync(user, "AUTH_LOGIN_IP_DENIED", user.UserCode, "Failure", "Firma IP kuralı erişimi engelledi.", ct);
            throw new ForbiddenOperationException("TENANT_IP_ACCESS_DENIED", "Bu IP adresinden firmanızın paneline erişilemez.");
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, password!);
        }

        user.FailedLoginCount = 0;
        user.LockoutUntil = null;
        user.LastLoginAt = now;
        user.UpdatedAt = now;
        await users.UpdateAsync(user, ct);
        await AuditAsync(user, "AUTH_LOGIN_SUCCESS", user.UserCode, "Success", recoveryUsed ? "Kurtarma kodu kullanıldı" : null, ct);
        TimeSpan? lifetime = null;
        if (user.TenantId is { } policyTenant && (await policies.GetAsync(policyTenant, ct)).SessionMinutes is { } minutes)
        {
            lifetime = TimeSpan.FromMinutes(minutes);
        }

        return new LoginResult(LoginOutcome.Success, tokens.IssueForUser(user, user.TotpEnabled, lifetime), UserView.From(user, now), null);
    }

    public async Task<LoginResult> LoginVisitorAsync(IPAddress? address, CancellationToken ct)
    {
        var user = await demo.FindVisitorAsync(ct) ?? throw new NotFoundException("Bu sitede tanıtım girişi kapalı.");
        if (!ipAccess.Allows(address, user.TenantId!.Value))
        {
            throw new ForbiddenOperationException("TENANT_IP_ACCESS_DENIED", "Bu IP adresinden firmanızın paneline erişilemez.");
        }

        await AuditAsync(user, "AUTH_LOGIN_SUCCESS", user.UserCode, "Success", "Tanıtım girişi", ct);
        return new LoginResult(LoginOutcome.Success, tokens.IssueForUser(user, false, VisitorSession), UserView.From(user, clock.UtcNow), null);
    }

    public async Task<bool> VisitorLoginAvailableAsync(CancellationToken ct) => await demo.FindVisitorAsync(ct) is not null;

    private async Task RejectVisitorAsync(CancellationToken ct)
    {
        if (await demo.FindVisitorAsync(ct) is { } visitor && visitor.UserCode == UserRepository.Normalize(context.RequireUser()))
        {
            throw new ForbiddenOperationException("ACCESS_DENIED", "Tanıtım hesabının güvenlik ayarları değiştirilemez.");
        }
    }

    public async Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct)
    {
        await RejectVisitorAsync(ct);
        var user = await CurrentUserAsync(ct);
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
        {
            throw new ForbiddenOperationException("PASSWORD_WRONG", "Mevcut şifre hatalı.");
        }

        SetPassword(user, newPassword, mustChange: false);
        await users.UpdateAsync(user, ct);
        await AuditAsync(user, "AUTH_PASSWORD_CHANGED", user.UserCode, "Success", null, ct);
    }

    public async Task<IssuedToken> RenewAsync(string password, string? totpCode, DateTimeOffset sessionEnd, CancellationToken ct)
    {
        await RejectVisitorAsync(ct);
        var user = await ReauthenticateAsync(password, totpCode, ct);
        return tokens.IssueForUser(user, user.TotpEnabled, sessionEnd - clock.UtcNow);
    }

    public Task<UserAccount> ReauthenticateAsync(string password, string? totpCode, CancellationToken ct) => WithFreshUserAsync(async () =>
    {
        var user = await CurrentUserAsync(ct);
        var now = clock.UtcNow;
        if (!user.IsActive || user.IsLockedOut(now)) throw new ForbiddenOperationException("ACCOUNT_LOCKED", "Hesap geçici olarak kilitlendi. Lütfen daha sonra tekrar deneyin.");
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed)
        {
            await FailAsync(user, "Yeniden doğrulamada hatalı şifre", ct);
            throw new ForbiddenOperationException("PASSWORD_WRONG", "Mevcut şifre hatalı.");
        }

        if (user.TotpEnabled)
        {
            if (string.IsNullOrWhiteSpace(totpCode)) throw new ValidationFailedException("TOTP_REQUIRED", "İki adımlı doğrulama kodu gerekli.", []);
            if (VerifySecondFactor(user, totpCode, now) == SecondFactor.Rejected)
            {
                await FailAsync(user, "Yeniden doğrulamada hatalı kod", ct);
                throw new ForbiddenOperationException("TOTP_INVALID", "Doğrulama kodu hatalı.");
            }
        }

        user.FailedLoginCount = 0;
        user.UpdatedAt = now;
        await users.UpdateAsync(user, ct);
        await AuditAsync(user, "AUTH_REAUTHENTICATED", user.UserCode, "Success", null, ct);
        return user;
    }, ct);

    public Task LogoutEverywhereAsync(CancellationToken ct) => WithFreshUserAsync(async () =>
    {
        var user = await CurrentUserAsync(ct);
        if (await demo.FindVisitorAsync(ct) is { } visitor && visitor.Id == user.Id)
        {
            await AuditAsync(user, "AUTH_LOGOUT", user.UserCode, "Success", "Tanıtım girişi", ct);
            return true;
        }

        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = clock.UtcNow;
        await users.UpdateAsync(user, ct);
        await AuditAsync(user, "AUTH_LOGOUT", user.UserCode, "Success", null, ct);
        return true;
    }, ct);

    public async Task<TotpSetup> BeginTotpSetupAsync(string password, CancellationToken ct)
    {
        await RejectVisitorAsync(ct);
        if ((await CurrentUserAsync(ct)).TotpEnabled)
        {
            throw new DomainException("TOTP_ALREADY_ENABLED", "İki adımlı doğrulama zaten etkin.");
        }

        await ReauthenticateAsync(password, null, ct);
        var user = await CurrentUserAsync(ct);
        var secret = Totp.NewSecret();
        ProtectTotp(user, new TotpMaterial(Convert.ToBase64String(secret), []));
        user.UpdatedAt = clock.UtcNow;
        await users.UpdateAsync(user, ct);
        var uri = Totp.OtpAuthUri("GIB Framework", user.UserCode, secret);
        return new TotpSetup(Totp.ToBase32(secret), uri, qr.RenderPng(uri, 5));
    }

    public async Task<IReadOnlyList<string>> EnableTotpAsync(string code, CancellationToken ct)
    {
        await RejectVisitorAsync(ct);
        var user = await CurrentUserAsync(ct);
        if (user.TotpSecretProtected is null)
        {
            throw new DomainException("TOTP_NOT_STARTED", "Önce iki adımlı doğrulama kurulumunu başlatın.");
        }

        if (user.TotpEnabled)
        {
            throw new DomainException("TOTP_ALREADY_ENABLED", "İki adımlı doğrulama zaten etkin.");
        }

        var material = UnprotectTotp(user);
        var step = Totp.Verify(Convert.FromBase64String(material.Secret), code, clock.UtcNow, null)
            ?? throw new ValidationFailedException("TOTP_INVALID", "Doğrulama kodu hatalı.", []);
        var codes = NewRecoveryCodes(user, material);
        user.TotpEnabled = true;
        user.TotpLastStep = step;
        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = clock.UtcNow;
        await users.UpdateAsync(user, ct);
        await AuditAsync(user, "AUTH_TOTP_ENABLED", user.UserCode, "Success", null, ct);
        return codes;
    }

    public async Task<IReadOnlyList<string>> RenewRecoveryCodesAsync(string password, string? totpCode, CancellationToken ct)
    {
        await RejectVisitorAsync(ct);
        var user = await ReauthenticateEnabledAsync(password, totpCode, ct);
        var codes = NewRecoveryCodes(user, UnprotectTotp(user));
        user.UpdatedAt = clock.UtcNow;
        await users.UpdateAsync(user, ct);
        await AuditAsync(user, "AUTH_TOTP_RECOVERY_RENEWED", user.UserCode, "Success", null, ct);
        return codes;
    }

    public async Task ResetOwnTotpAsync(string password, string? totpCode, CancellationToken ct)
    {
        await RejectVisitorAsync(ct);
        var user = await ReauthenticateEnabledAsync(password, totpCode, ct);
        ClearTotp(user);
        await users.UpdateAsync(user, ct);
        await AuditAsync(user, "AUTH_TOTP_RESET", user.UserCode, "Success", null, ct);
    }

    public void ClearTotp(UserAccount user)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.TotpEnabled = false;
        user.TotpSecretProtected = null;
        user.TotpLastStep = null;
        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = clock.UtcNow;
    }

    private async Task<UserAccount> ReauthenticateEnabledAsync(string password, string? totpCode, CancellationToken ct)
    {
        await ReauthenticateAsync(password, totpCode, ct);
        var user = await CurrentUserAsync(ct);
        return user.TotpEnabled ? user : throw new DomainException("TOTP_NOT_STARTED", "Önce iki adımlı doğrulama kurulumunu başlatın.");
    }

    public async Task<UserView> MeAsync(CancellationToken ct) => UserView.From(await CurrentUserAsync(ct), clock.UtcNow);

    public void SetPassword(UserAccount user, string password, bool mustChange)
    {
        ArgumentNullException.ThrowIfNull(user);
        var errors = PasswordPolicy.Validate(password, user.UserCode);
        if (errors.Count > 0)
        {
            throw new ValidationFailedException("PASSWORD_POLICY", "Şifre politikaya uymuyor.", errors);
        }

        user.PasswordHash = hasher.HashPassword(user, password);
        user.MustChangePassword = mustChange;
        user.FailedLoginCount = 0;
        user.LockoutUntil = null;
        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = clock.UtcNow;
    }

    private async Task<LoginResult> FailAsync(UserAccount user, string reason, CancellationToken ct, bool passwordVerified = false)
    {
        var now = clock.UtcNow;
        user.FailedLoginCount++;
        var locked = false;
        if (user.FailedLoginCount >= MaxFailedAttempts)
        {
            user.LockoutUntil = now.Add(LockoutDuration);
            user.FailedLoginCount = 0;
            locked = true;
        }

        user.UpdatedAt = now;
        await users.UpdateAsync(user, ct);
        if (locked)
        {
            await notifier.LockedAsync(user, user.LockoutUntil!.Value, ct);
        }
        await AuditAsync(user, "AUTH_LOGIN_FAILED", user.UserCode, "Failure", reason, ct);
        return passwordVerified && user.LockoutUntil is { } until && until > now
            ? new LoginResult(LoginOutcome.LockedOut, null, null, until)
            : new LoginResult(LoginOutcome.InvalidCredentials, null, null, null);
    }

    private async Task<UserAccount> CurrentUserAsync(CancellationToken ct) =>
        await users.FindByCodeAsync(context.RequireUser(), ct) ?? throw new NotFoundException("Kullanıcı hesabı bulunamadı (yerel hesap değil).");

    private enum SecondFactor
    {
        Rejected,
        Totp,
        RecoveryCode,
    }

    private sealed record TotpMaterial(string Secret, string[] Recovery);

    private SecondFactor VerifySecondFactor(UserAccount user, string code, DateTimeOffset now)
    {
        var material = UnprotectTotp(user);
        if (Totp.Verify(Convert.FromBase64String(material.Secret), code, now, user.TotpLastStep) is { } step)
        {
            user.TotpLastStep = step;
            return SecondFactor.Totp;
        }

        var presented = RecoveryHash(material.Secret, code);
        var match = Array.FindIndex(material.Recovery, stored => CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(stored), Convert.FromBase64String(presented)));
        if (match < 0)
        {
            return SecondFactor.Rejected;
        }

        ProtectTotp(user, material with { Recovery = [.. material.Recovery.Where((_, index) => index != match)] });
        return SecondFactor.RecoveryCode;
    }

    private string[] NewRecoveryCodes(UserAccount user, TotpMaterial material)
    {
        var codes = Enumerable.Range(0, Totp.RecoveryCodeCount).Select(_ => Totp.NewRecoveryCode()).ToArray();
        ProtectTotp(user, material with { Recovery = [.. codes.Select(code => RecoveryHash(material.Secret, code))] });
        return codes;
    }

    private static string RecoveryHash(string secret, string code) =>
        Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(secret), Encoding.UTF8.GetBytes(Totp.NormalizeRecoveryCode(code))).AsSpan(0, 16));

    private void ProtectTotp(UserAccount user, TotpMaterial material) => user.TotpSecretProtected = _totpProtector.Protect(JsonSerializer.Serialize(material));

    private TotpMaterial UnprotectTotp(UserAccount user)
    {
        var text = _totpProtector.Unprotect(user.TotpSecretProtected!);
        return text.StartsWith('{') ? JsonSerializer.Deserialize<TotpMaterial>(text)! : new TotpMaterial(text, []);
    }

    private Task AuditAsync(UserAccount? user, string action, string userCode, string result, string? reason, CancellationToken ct) =>
        audit.AppendAuthenticationAsync(
            user?.TenantId ?? Guid.Empty,
            user?.UserCode,
            user?.Roles ?? [],
            context.Ip,
            new AuditEntry(action, "User", UserRepository.Normalize(userCode), result, FailureReason: reason),
            ct);
}
