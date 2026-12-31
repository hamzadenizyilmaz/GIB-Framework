using System.ComponentModel.DataAnnotations;
using GIBFramework.DAL.Signing;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.Background;
using GIBFramework.Middleware;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Signing;
using GIBFramework.Services.Invoices;
using GIBFramework.Services.Signing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GIBFramework.Controllers;

public sealed record SaveSigningPolicyRequest(SigningMethod Method, bool AutoApprove, decimal? AutoApproveLimit);

public sealed record AssignServerKeyRequest(
    SigningMode Source,
    [Required, StringLength(128)] string Thumbprint,
    [StringLength(20)] string? StoreLocation,
    [StringLength(100)] string? Module);

public sealed record BulkSignRequest([Required, MaxLength(SigningQueueService.MaxBulk)] IReadOnlyList<Guid> InvoiceIds);

public sealed record RetrySigningRequest([MaxLength(500)] IReadOnlyList<Guid>? JobIds);

public sealed record DeviceHeartbeatRequest(
    Guid DeviceId,
    [Required, StringLength(100)] string Name,
    [StringLength(40)] string? AppVersion,
    [MaxLength(50)] IReadOnlyList<DeviceCertificate>? Certificates);

public sealed record SigningPolicyView(
    SigningMethod Method,
    SigningKeyReference? ServerKey,
    string? KeyApprovedBy,
    DateTimeOffset? KeyApprovedAt,
    bool AutoApprove,
    decimal? AutoApproveLimit,
    string? UpdatedBy,
    DateTimeOffset? UpdatedAt);

[ApiController]
[Route("v3/api/esign")]
[Authorize(AuthenticationSchemes = "Bearer")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SigningCenterController(
    SigningRepository repository,
    SigningPolicyService policies,
    SigningQueueService queue,
    SigningDeviceService devices,
    WebSigningSessionStore sessions,
    ISigningCertificateProvider certificates,
    CertificateValidationService validation,
    ITenantRepository tenants,
    InvoiceService invoices,
    WorkerWakeup wakeup,
    ITenantContext context,
    IAuditTrail audit,
    IClock clock) : ControllerBase
{
    [HttpGet("policy")]
    [Authorize(Policy = Policies.InvoiceRead)]
    public async Task<SigningPolicyView> GetPolicy(CancellationToken ct) => View(await policies.GetAsync(context.RequireTenant(), ct));

    [HttpPut("policy")]
    [HttpPost("policy/update")]
    [Authorize(Policy = Policies.SettingsManage)]
    public async Task<SigningPolicyView> SavePolicy([FromBody] SaveSigningPolicyRequest request, CancellationToken ct)
    {
        var saved = await policies.SaveAsync(context.RequireTenant(), request.Method, request.AutoApprove, request.AutoApproveLimit, ct);
        wakeup.PulseSigning();
        return View(saved);
    }

    [HttpGet("server-keys")]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<IActionResult> ServerKeys(CancellationToken ct)
    {
        var tenant = context.TenantId is { } id ? await tenants.GetAsync(id, ct) : null;
        var (found, modules) = policies.ServerCertificates(tenant?.Profile.TaxId);
        return Ok(new { certificates = found, modules });
    }

    [HttpPut("server-key")]
    [HttpPost("server-key/update")]
    [RequireRecentAuth]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<SigningPolicyView> AssignServerKey([FromBody] AssignServerKeyRequest request, CancellationToken ct) =>
        View(await policies.AssignKeyAsync(context.RequireTenant(), new SigningKeyReference(request.Source, request.Thumbprint, request.StoreLocation, request.Module), ct));

    [HttpDelete("server-key")]
    [HttpPost("server-key/delete")]
    [RequireRecentAuth]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<SigningPolicyView> RemoveServerKey(CancellationToken ct) => View(await policies.AssignKeyAsync(context.RequireTenant(), null, ct));

    [HttpPost("server-key/test")]
    [Authorize(Policy = Policies.SettingsManage)]
    public async Task<SigningKeyInspection> TestServerKey(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var policy = await policies.GetAsync(tenantId, ct);
        var result = policy.Key is { } key
            ? await policies.InspectAsync(tenantId, key, ct)
            : throw new ValidationFailedException("SIGN_SERVER_KEY_REQUIRED", "Bu firmaya atanmış bir HSM veya sunucu sertifikası yok.", []);
        await audit.AppendActorAsync(tenantId, new AuditEntry("SIGNING_KEY_TESTED", "SigningPolicy", tenantId.ToString(), result.Ready ? "Success" : "Failure", new { result.Code }), ct);
        if (result.Ready)
        {
            await repository.RetryAsync(tenantId, [], clock.UtcNow, ct);
            wakeup.PulseSigning();
        }

        return result;
    }

    [HttpGet("certificate-check")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<CertificateReport> CheckCertificate(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var taxId = (await tenants.GetAsync(tenantId, ct))?.Profile.TaxId;
        using var signing = SigningScope.Use(await policies.InteractiveKeyAsync(tenantId, ct));
        if (sessions.TryGetPublicCertificate(tenantId, context.RequireUser(), out var bridge))
        {
            using (bridge) return await validation.ValidateAsync(bridge, taxId, ct);
        }

        using var certificate = certificates.GetSigningCertificate();
        return await validation.ValidateAsync(certificate, taxId, ct);
    }

    [HttpGet("queue")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public Task<SigningJobPage> Queue([FromQuery] string view = "open", [FromQuery, Range(1, 100_000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 25, CancellationToken ct = default) =>
        repository.JobsAsync(context.RequireTenant(), view, page, pageSize, ct);

    [HttpGet("queue/summary")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public Task<SigningJobCounts> QueueSummary(CancellationToken ct) => repository.CountsAsync(context.RequireTenant(), ct);

    [HttpPost("queue/sign")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public Task<IReadOnlyList<BulkSignItem>> SignQueue([FromBody] BulkSignRequest request, CancellationToken ct) =>
        queue.SignManyAsync(context.RequireTenant(), request.InvoiceIds, invoices, ct);

    [HttpPost("queue/retry")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> RetryQueue([FromBody] RetrySigningRequest request, CancellationToken ct)
    {
        var count = await queue.RetryAsync(context.RequireTenant(), request.JobIds ?? [], ct);
        wakeup.PulseSigning();
        return Ok(new { count });
    }

    [HttpGet("devices")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> Devices(CancellationToken ct)
    {
        var now = clock.UtcNow;
        return Ok((await devices.ListAsync(context.RequireTenant(), ct)).Select(d => new
        {
            d.Id, d.Name, d.UserId, d.AppVersion, d.Certificates, d.CreatedAt, d.LastSeenAt, d.RevokedAt, d.RevokedBy,
            online = d.RevokedAt is null && now - d.LastSeenAt <= SigningDeviceService.OnlineWindow,
        }));
    }

    [HttpPost("devices/heartbeat")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public Task<DeviceHeartbeat> Heartbeat([FromBody] DeviceHeartbeatRequest request, CancellationToken ct) =>
        devices.HeartbeatAsync(context.RequireTenant(), request.DeviceId, request.Name, request.AppVersion, request.Certificates ?? [], ct);

    [HttpDelete("devices/{id:guid}")]
    [HttpPost("devices/{id:guid}/delete")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> RevokeDevice(Guid id, CancellationToken ct)
    {
        await devices.RevokeAsync(context.RequireTenant(), id, ct);
        return NoContent();
    }

    [HttpPost("devices/{id:guid}/restore")]
    [Authorize(Policy = Policies.InvoiceSign)]
    public async Task<IActionResult> RestoreDevice(Guid id, CancellationToken ct)
    {
        await devices.RestoreAsync(context.RequireTenant(), id, ct);
        return NoContent();
    }

    private static SigningPolicyView View(SigningPolicy p) =>
        new(p.Method, p.Key, p.KeyApprovedBy, p.KeyApprovedAt, p.AutoApprove, p.AutoApproveLimit, p.UpdatedBy, p.UpdatedAt);
}
