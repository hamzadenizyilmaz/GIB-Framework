using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;

namespace GIBFramework.Infrastructure.GibPortal;

public sealed record EFaturaPortalSession(
    Guid TenantId,
    string OwnerUserId,
    GibPortalEnvironment Environment,
    string PortalUserCodeMasked,
    string PortalTaxId,
    string PortalTitle,
    DateTimeOffset ConnectedAt);

public sealed class EFaturaPortalSessionStore(IMemoryCache cache, IDataProtectionProvider dataProtection, GibPortalOptions portalOptions)
{
    private readonly IDataProtector _protector = dataProtection.CreateProtector("GIBFramework.EFaturaPortal.Token.v1");

    public void Save(EFaturaPortalSession session, string token)
    {
        ArgumentNullException.ThrowIfNull(session);
        cache.Set(Key(session.TenantId, session.OwnerUserId), new Entry(session, _protector.Protect(token)), new MemoryCacheEntryOptions
        {
            SlidingExpiration = TimeSpan.FromMinutes(Math.Clamp(portalOptions.SessionIdleMinutes, 1, 240)),
            AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(8),
        });
    }

    public (EFaturaPortalSession Session, string Token)? Get(Guid tenantId, string userId) =>
        cache.TryGetValue<Entry>(Key(tenantId, userId), out var entry) && entry is not null
            ? (entry.Session, _protector.Unprotect(entry.ProtectedToken))
            : null;

    public void Remove(Guid tenantId, string userId) => cache.Remove(Key(tenantId, userId));

    private static string Key(Guid tenantId, string userId) => $"efaturaportal:{tenantId:N}:{userId.ToLowerInvariant()}";

    private sealed record Entry(EFaturaPortalSession Session, string ProtectedToken);
}
