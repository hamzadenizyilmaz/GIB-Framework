using GIBFramework.DAL.Identity;
using GIBFramework.DAL.Signing;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.Background;
using GIBFramework.Infrastructure.Signing;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Messaging;
using GIBFramework.Models.Signing;
using GIBFramework.Services.Messaging;

namespace GIBFramework.Services.Signing;

public sealed record DeviceHeartbeat(bool Accepted, SigningMethod Method, SigningJobCounts Queue, string? TenantTaxId);

public sealed class SigningDeviceService(
    SigningRepository repository,
    SigningProviderFactory providers,
    ITenantRepository tenants,
    IUserRepository users,
    NotificationService notifications,
    SigningOptions options,
    ITenantContext context,
    IAuditTrail audit,
    IClock clock)
{
    public static readonly TimeSpan OnlineWindow = TimeSpan.FromMinutes(3);

    public async Task<DeviceHeartbeat> HeartbeatAsync(Guid tenantId, Guid deviceId, string name, string? version, IReadOnlyList<DeviceCertificate> certificates, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        if (deviceId == Guid.Empty || string.IsNullOrWhiteSpace(name)) throw new ValidationFailedException("SIGN_DEVICE_INVALID", "Cihaz kimliği ve adı zorunludur.", []);
        var now = clock.UtcNow;
        var known = (await repository.DevicesAsync(tenantId, ct)).Any(d => d.Id == deviceId);
        var accepted = await repository.SeenAsync(tenantId, new SigningDevice(deviceId, context.RequireUser(), name.Trim(), version, certificates, null, now, now, null, null), ct);
        if (accepted && !known) await audit.AppendActorAsync(tenantId, new AuditEntry("SIGNING_DEVICE_REGISTERED", "SigningDevice", deviceId.ToString(), Data: new { name, version }), ct);
        var policy = await repository.PolicyAsync(tenantId, ct);
        return new DeviceHeartbeat(accepted, policy.Method, await repository.CountsAsync(tenantId, ct), (await tenants.GetAsync(tenantId, ct))?.Profile.TaxId);
    }

    public Task<IReadOnlyList<SigningDevice>> ListAsync(Guid tenantId, CancellationToken ct) => repository.DevicesAsync(tenantId, ct);

    public async Task RevokeAsync(Guid tenantId, Guid deviceId, CancellationToken ct)
    {
        if (!await repository.RevokeDeviceAsync(tenantId, deviceId, context.RequireUser(), clock.UtcNow, ct)) throw new NotFoundException("Etkin imza cihazı bulunamadı.");
        await audit.AppendActorAsync(tenantId, new AuditEntry("SIGNING_DEVICE_REVOKED", "SigningDevice", deviceId.ToString()), ct);
    }

    public async Task RestoreAsync(Guid tenantId, Guid deviceId, CancellationToken ct)
    {
        if (!await repository.RestoreDeviceAsync(tenantId, deviceId, ct)) throw new NotFoundException("Kaldırılmış imza cihazı bulunamadı.");
        await audit.AppendActorAsync(tenantId, new AuditEntry("SIGNING_DEVICE_RESTORED", "SigningDevice", deviceId.ToString()), ct);
    }

    public async Task EnsureActiveAsync(Guid tenantId, Guid? deviceId, CancellationToken ct)
    {
        if (deviceId is { } id && (await repository.DevicesAsync(tenantId, ct)).FirstOrDefault(d => d.Id == id) is not { RevokedAt: null })
            throw new ForbiddenOperationException("SIGN_DEVICE_REVOKED", "Bu imza cihazının kaydı bulunamadı veya kaldırılmış. E-İmza Merkezi'ndeki cihaz listesini denetleyin.");
    }

    public async Task NotifyExpiringAsync(CancellationToken ct)
    {
        foreach (var policy in await repository.KeyPoliciesAsync(ct))
        {
            try
            {
                using var credential = providers.Open(policy.Key!);
                var notice = await NotifyAsync(policy.TenantId, WebSigningSessionStore.ExtractCommonName(credential.Certificate.Subject), "Sunucu / HSM", credential.Certificate.NotAfter, policy.KeyNoticeDays, ct);
                if (notice != policy.KeyNoticeDays) await repository.SetKeyNoticeAsync(policy.TenantId, notice, ct);
            }
            catch (Exception ex) when (ex is DomainException or ProviderUnavailableException)
            {
            }
        }

        foreach (var (tenantId, device) in await repository.ActiveDevicesAsync(clock.UtcNow.AddDays(-30), ct))
        {
            var taxId = (await tenants.GetAsync(tenantId, ct))?.Profile.TaxId;
            if (device.Certificates.Where(c => c.OwnerTaxId == taxId).MaxBy(c => c.ValidTo) is not { } certificate) continue;
            var notice = await NotifyAsync(tenantId, WebSigningSessionStore.ExtractCommonName(certificate.Subject), device.Name, certificate.ValidTo, device.NoticeDays, ct);
            if (notice != device.NoticeDays) await repository.SetDeviceNoticeAsync(tenantId, device.Id, notice, ct);
        }
    }

    private async Task<int?> NotifyAsync(Guid tenantId, string certificate, string location, DateTimeOffset validTo, int? previous, CancellationToken ct)
    {
        var days = CertificateExpiryMonitor.DaysLeft(validTo.UtcDateTime, clock.UtcNow);
        if (options.ExpiryAlertDays.Where(d => days <= d).Select(d => (int?)d).Min() is not { } threshold) return null;
        if (previous <= threshold) return previous;
        var recipients = (await users.ListAsync(tenantId, ct))
            .Where(u => u.IsActive && u.Roles.Any(r => Policies.Map[Policies.InvoiceSign].Contains(r)))
            .Select(u => new NotificationRecipient(u.DisplayName, u.Email, u.Phone)).ToList();
        if (recipients.Count == 0) return previous;
        var result = await notifications.TryNotifyAsync(new NotificationRequest(tenantId, TemplateKeys.CertificateExpiring, recipients, new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["sertifika.ad"] = certificate,
            ["sertifika.konum"] = location,
            ["sertifika.bitis"] = TurkeyTime.ToTurkey(validTo).ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture),
            ["sertifika.kalan"] = days < 0 ? "Süresi doldu" : $"{days} gün",
        }, "system", "Certificate", tenantId.ToString()), ct);
        return result.Queued > 0 ? threshold : previous;
    }
}
