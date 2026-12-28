using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;

namespace GIBFramework.Infrastructure.GibPortal;

public sealed record GibPortalSession(
    Guid TenantId,
    string OwnerUserId,
    GibPortalEnvironment Environment,
    string PortalUserCodeMasked,
    string PortalTaxId,
    string PortalTitle,
    DateTimeOffset ConnectedAt,
    string? ConnectedBy = null,
    string? ConnectedByName = null);

public sealed class GibPortalSessionStore(IMemoryCache cache, IDataProtectionProvider dataProtection, GibPortalOptions options, Background.MaintenanceGate? maintenance = null)
{
    private static readonly TimeSpan SmsLifetime = TimeSpan.FromMinutes(5);
    private readonly IDataProtector _protector = dataProtection.CreateProtector("GIBFramework.GibPortal.Token.v1");

    public void Save(GibPortalSession session, string token)
    {
        ArgumentNullException.ThrowIfNull(session);
        cache.Set(Key(session.TenantId), new Entry(session, _protector.Protect(token)), new MemoryCacheEntryOptions
        {
            SlidingExpiration = TimeSpan.FromMinutes(Math.Clamp(options.SessionIdleMinutes, 1, 240)),
            AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(8),
        });
    }

    public (GibPortalSession Session, string Token)? Get(Guid tenantId) =>
        cache.TryGetValue<Entry>(Key(tenantId), out var entry) && entry is not null
            ? (entry.Session, _protector.Unprotect(entry.ProtectedToken))
            : null;

    public void Remove(Guid tenantId) => cache.Remove(Key(tenantId));

    public void SavePendingSms(GibPortalSession session, Guid invoiceId, Guid ettn, string oid)
    {
        cache.Set(SmsKey(session, invoiceId, ettn), _protector.Protect(oid), SmsLifetime);
        maintenance?.Hold(SmsKey(session, invoiceId, ettn), SmsLifetime);
    }

    public string? GetPendingSms(GibPortalSession session, Guid invoiceId, Guid ettn) =>
        cache.TryGetValue<string>(SmsKey(session, invoiceId, ettn), out var oid) && oid is not null ? _protector.Unprotect(oid) : null;

    public void RemovePendingSms(GibPortalSession session, Guid invoiceId, Guid ettn)
    {
        cache.Remove(SmsKey(session, invoiceId, ettn));
        maintenance?.Release(SmsKey(session, invoiceId, ettn));
    }

    private static string Key(Guid tenantId) => $"gibportal:{tenantId:N}";

    private static string SmsKey(GibPortalSession session, Guid invoiceId, Guid ettn) =>
        $"gibsms:{session.TenantId:N}:{session.Environment}:{session.ConnectedAt.UtcTicks}:{invoiceId:N}:{ettn:N}";

    private sealed record Entry(GibPortalSession Session, string ProtectedToken);
}
