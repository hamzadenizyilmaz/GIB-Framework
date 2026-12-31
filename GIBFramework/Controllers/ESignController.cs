using System.ComponentModel.DataAnnotations;
using GIBFramework.Base.Extensions;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure;
using GIBFramework.Infrastructure.Background;
using GIBFramework.Mapper;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Invoices;
using GIBFramework.Services.Signing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace GIBFramework.Controllers;

public sealed record ConnectWindowsStoreCertRequest(
    [Required, StringLength(128)] string Thumbprint,
    [StringLength(32)] string StoreLocation = "CurrentUser",
    bool VerifyPrivateKey = true,
    bool SaveAsServerDefault = false);

public sealed record ConnectLocalBridgeRequest(
    [Required, StringLength(200)] string BridgeUrl,
    [Required, StringLength(128)] string Thumbprint,
    [StringLength(32)] string StoreLocation,
    [Required, StringLength(500)] string Subject,
    [StringLength(500)] string? Issuer,
    [StringLength(128)] string? SerialNumber,
    [StringLength(11)] string? OwnerTaxId,
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo,
    [MaxLength(64 * 1024)] byte[]? Certificate = null);

public sealed record PrepareClientSignRequest(
    [Required] string CertificateBase64);

public sealed record CompleteClientSignRequest(
    string? SignatureValueBase64 = null,
    string? SignedXmlBase64 = null,
    Guid? DeviceId = null);

[ApiController]
[Route("v3/api/esign")]
[Authorize(AuthenticationSchemes = "Bearer")]
public sealed class ESignController(
    WebSigningSessionStore sessions,
    ISigningCertificateProvider certificates,
    AppSettingsSync appSettings,
    ITenantRepository tenants,
    InvoiceService invoices,
    ITenantContext context,
    IAuditTrail audit,
    IClock clock,
    Infrastructure.Background.MaintenanceGate maintenance,
    IHostEnvironment environment) : ControllerBase
{
    private const string LocalBridgeDefaultUrl = "http://127.0.0.1:18543";
    private const string GibOfficialSignerUrl = "https://localhost:8543";

    [HttpGet("status")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var userId = context.RequireUser();
        var tenantId = context.TenantId;
        var tenant = tenantId is { } tid ? await tenants.GetAsync(tid, ct) : null;
        var tenantTaxId = tenant?.Profile.TaxId;
        var webSession = tenantId is { } activeTenant
            ? sessions.GetStatus(activeTenant, userId, tenantTaxId)
            : new WebSigningSessionView(false, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

        object serverDefault;
        try
        {
            var cert = certificates.GetSigningCertificate();
            serverDefault = !WebSigningSessionStore.IsServerCertificateVisible(certificates.Mode, cert, tenantTaxId, User.IsInRole(Roles.PlatformSuperAdmin)) ? ForeignServerCertificate : new
            {
                configured = true,
                mode = certificates.Mode.ToString(),
                cert.Subject,
                commonName = WebSigningSessionStore.ExtractCommonName(cert.Subject),
                cert.Issuer,
                cert.SerialNumber,
                cert.Thumbprint,
                ownerTaxId = XadesSigner.OwnerTaxId(cert),
                category = WebSigningSessionStore.ClassifyCertificate(cert.Subject, cert.Issuer),
                validFrom = cert.NotBefore,
                validTo = cert.NotAfter,
                expired = cert.NotAfter.ToUniversalTime() <= clock.UtcNow.UtcDateTime,
                daysLeft = CertificateExpiryMonitor.DaysLeft(cert.NotAfter, clock.UtcNow),
            };
        }
        catch (DomainException ex)
        {
            serverDefault = new { configured = false, mode = certificates.Mode.ToString(), code = ex.Code, title = ex.Message };
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            serverDefault = new { configured = false, mode = certificates.Mode.ToString(), code = "CERTIFICATE_NOT_CONFIGURED", title = ex.Message };
        }

        var localDev = environment.IsDevelopment() || environment.IsEnvironment(ServiceCollectionExtensions.DemoEnvironment);
        return Ok(new
        {
            session = webSession,
            serverDefault,
            tenantTaxId,
            tenantTitle = tenant?.Profile.Title,
            isWindowsHost = OperatingSystem.IsWindows(),
            allowDevCertificate = localDev,
            canSign = User.IsInRole(Roles.PlatformSuperAdmin)
                || User.IsInRole(Roles.TenantOwner)
                || User.IsInRole(Roles.AccountingManager)
                || User.IsInRole(Roles.Accountant),
            isPlatformAdmin = User.IsInRole(Roles.PlatformSuperAdmin),
            localBridgeUrl = LocalBridgeDefaultUrl,
            gibOfficialSignerUrl = GibOfficialSignerUrl,
        });
    }

    private object ForeignServerCertificate => new
    {
        configured = false,
        mode = certificates.Mode.ToString(),
        code = "SIGN_CERT_TAXID_MISMATCH",
        title = "Sunucunun varsayılan sertifikası bu firmaya ait değil.",
    };

    [HttpGet("certificates")]
    [Authorize(Policy = Policies.InvoiceSign)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DiscoverCertificates(CancellationToken ct)
    {
        var tenantId = context.TenantId;
        var tenant = tenantId is { } tid ? await tenants.GetAsync(tid, ct) : null;
        var items = sessions.DiscoverWindowsCertificates(tenant?.Profile.TaxId, User.IsInRole(Roles.PlatformSuperAdmin));
        return Ok(new
        {
            isWindowsHost = OperatingSystem.IsWindows(),
            tenantTaxId = tenant?.Profile.TaxId,
            items,
        });
    }

    [HttpPost("connect-store")]
    [Authorize(Policy = Policies.InvoiceSign)]
    [EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
    public async Task<IActionResult> ConnectStore([FromBody] ConnectWindowsStoreCertRequest request, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        var tenant = await tenants.GetAsync(tenantId, ct);
        var status = sessions.ConnectWindowsStore(
            tenantId,
            userId,
            request.Thumbprint,
            request.StoreLocation,
            request.VerifyPrivateKey,
            tenant?.Profile.TaxId,
            User.IsInRole(Roles.PlatformSuperAdmin));

        if (request.SaveAsServerDefault)
        {
            if (!User.IsInRole(Roles.PlatformSuperAdmin))
            {
                throw new ForbiddenOperationException("ESIGN_SERVER_DEFAULT_FORBIDDEN", "Sunucu varsayılan sertifikasını yalnızca platform yöneticisi değiştirebilir.");
            }

            var current = appSettings.GetSystemSettings();
            var updated = current with
            {
                Signing = current.Signing with
                {
                    Mode = nameof(SigningMode.WindowsStore),
                    StoreLocation = request.StoreLocation,
                    Thumbprint = status.Thumbprint ?? request.Thumbprint,
                },
            };
            appSettings.SaveSystemSettings(updated);
        }

        await audit.AppendActorAsync(tenantId, new AuditEntry("ESIGN_CONNECTED", "ESignSession", status.Thumbprint ?? "store", Data: new
        {
            source = status.Source,
            status.Category,
            status.OwnerTaxId,
            status.StoreLocation,
            request.SaveAsServerDefault,
        }), ct);

        return Ok(status);
    }

    [HttpPost("connect-pfx")]
    [Authorize(Policy = Policies.InvoiceSign)]
    [EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
    [RequestSizeLimit(1024 * 1024 + 65536)]
    public async Task<IActionResult> ConnectPfx(IFormFile file, [FromForm] string? password, CancellationToken ct)
    {
        if (file is null || file.Length is 0 or > 1024 * 1024)
        {
            throw new ValidationFailedException("ESIGN_PFX_SIZE", "Lütfen geçerli bir .pfx veya .p12 dosyası seçin (en fazla 1 MB).", []);
        }

        using var ms = new MemoryStream((int)file.Length);
        await file.CopyToAsync(ms, ct);
        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        var tenant = await tenants.GetAsync(tenantId, ct);

        var status = sessions.ConnectPfx(tenantId, userId, ms.ToArray(), password ?? string.Empty, tenant?.Profile.TaxId);
        await audit.AppendActorAsync(tenantId, new AuditEntry("ESIGN_CONNECTED", "ESignSession", status.Thumbprint ?? "pfx", Data: new
        {
            source = status.Source,
            status.Category,
            status.OwnerTaxId,
        }), ct);

        return Ok(status);
    }

    [HttpPost("connect-bridge")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> ConnectBridge([FromBody] ConnectLocalBridgeRequest request, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        var tenant = await tenants.GetAsync(tenantId, ct);

        var status = sessions.ConnectLocalBridge(
            tenantId,
            userId,
            new LocalBridgeCertificateRegistration(
                request.BridgeUrl,
                request.Thumbprint,
                request.StoreLocation,
                request.Subject,
                request.Issuer ?? string.Empty,
                request.SerialNumber ?? string.Empty,
                request.OwnerTaxId,
                request.ValidFrom,
                request.ValidTo,
                request.Certificate),
            tenant?.Profile.TaxId);

        await audit.AppendActorAsync(tenantId, new AuditEntry("ESIGN_CONNECTED", "ESignSession", status.Thumbprint ?? "bridge", Data: new
        {
            source = status.Source,
            status.Category,
            status.OwnerTaxId,
            status.BridgeUrl,
        }), ct);

        return Ok(status);
    }

    [HttpPost("connect-dev")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> ConnectDev(CancellationToken ct)
    {
        if (!environment.IsDevelopment() && !environment.IsEnvironment(ServiceCollectionExtensions.DemoEnvironment))
        {
            throw new ForbiddenOperationException("ESIGN_DEV_FORBIDDEN", "Test sertifikası yalnızca geliştirme veya demo ortamında kullanılabilir.");
        }

        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        var tenant = await tenants.GetAsync(tenantId, ct);
        var status = sessions.ConnectDevSelfSigned(tenantId, userId, tenant?.Profile.TaxId);

        await audit.AppendActorAsync(tenantId, new AuditEntry("ESIGN_CONNECTED", "ESignSession", status.Thumbprint ?? "dev", Data: new
        {
            source = status.Source,
        }), ct);

        return Ok(status);
    }

    [HttpPost("test-sign")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> TestSign(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        var verifiedAt = sessions.TestSignActiveSession(tenantId, userId);
        await audit.AppendActorAsync(tenantId, new AuditEntry("ESIGN_TEST_VERIFIED", "ESignSession", userId), ct);
        return Ok(new { ok = true, verifiedAt, message = "İmza testi ve doğrulaması başarılı. E-İmza / Mali Mühür hazır." });
    }

    [HttpPost("disconnect")]
    public async Task<IActionResult> Disconnect(CancellationToken ct)
    {
        var userId = context.RequireUser();
        if (context.TenantId is { } tenantId)
        {
            if (sessions.Disconnect(tenantId, userId))
            {
                await audit.AppendActorAsync(tenantId, new AuditEntry("ESIGN_DISCONNECTED", "ESignSession", userId), ct);
            }
        }
        else
        {
            sessions.DisconnectUser(userId);
        }

        return NoContent();
    }

    [HttpPost("invoices/{id:guid}/sign")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> SignInvoice(Guid id, CancellationToken ct) =>
        Ok((await invoices.SignAsync(id, ct)).ToView(maskPersonalData: false));

    [HttpPost("invoices/{id:guid}/prepare")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> PrepareClientSign(Guid id, [FromBody] PrepareClientSignRequest request, CancellationToken ct)
    {
        byte[] certBytes;
        try
        {
            certBytes = Convert.FromBase64String(request.CertificateBase64);
        }
        catch (FormatException)
        {
            throw new ValidationFailedException("ESIGN_CERT_INVALID", "Sertifika Base64 biçiminde değil.", []);
        }

        var allowDev = environment.IsDevelopment() || environment.IsEnvironment(ServiceCollectionExtensions.DemoEnvironment);
        var prep = await invoices.PrepareClientSignAsync(id, certBytes, skipTaxIdCheck: allowDev, ct);
        maintenance.Hold(SignKey(id), TimeSpan.FromMinutes(10));
        return Ok(prep);
    }

    private static string SignKey(Guid invoiceId) => $"client-sign:{invoiceId:N}";

    [HttpPost("invoices/{id:guid}/complete")]
    [Infrastructure.Background.AllowDuringMaintenance]
    [Authorize(Policy = Policies.InvoiceSign)]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<IActionResult> CompleteClientSign(Guid id, [FromBody] CompleteClientSignRequest request, CancellationToken ct)
    {
        byte[]? sigBytes = null;
        byte[]? xmlBytes = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(request.SignatureValueBase64))
            {
                sigBytes = Convert.FromBase64String(request.SignatureValueBase64);
            }

            if (!string.IsNullOrWhiteSpace(request.SignedXmlBase64))
            {
                xmlBytes = Convert.FromBase64String(request.SignedXmlBase64);
            }
        }
        catch (FormatException)
        {
            throw new ValidationFailedException("ESIGN_PAYLOAD_INVALID", "İmza verisi Base64 biçiminde değil.", []);
        }

        var allowDev = environment.IsDevelopment() || environment.IsEnvironment(ServiceCollectionExtensions.DemoEnvironment);
        var updated = await invoices.CompleteClientSignAsync(id, sigBytes, xmlBytes, allowDev, ct, request.DeviceId);
        maintenance.Release(SignKey(id));
        return Ok(updated.ToView(maskPersonalData: false));
    }

    [HttpPost("invoices/{id:guid}/cancel-prepare")]
    [Infrastructure.Background.AllowDuringMaintenance]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> CancelClientSign(Guid id, [FromBody] DTOs.ReasonRequest? request, CancellationToken ct)
    {
        var updated = await invoices.CancelClientSignAsync(id, request?.Reason, ct);
        maintenance.Release(SignKey(id));
        return Ok(updated.ToView(maskPersonalData: false));
    }
}
