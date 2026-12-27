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
    DateTimeOffset ConnectedAt,
    string? ConnectedBy = null,
    string? ConnectedByName = null);

public sealed class EFaturaPortalSessionStore(IMemoryCache cache, IDataProtectionProvider dataProtection, GibPortalOptions portalOptions)
{
    private readonly IDataProtector _protector = dataProtection.CreateProtector("GIBFramework.EFaturaPortal.Token.v1");

    public void Save(EFaturaPortalSession session, string token)
    {
        ArgumentNullException.ThrowIfNull(session);
        cache.Set(Key(session.TenantId), new Entry(session, _protector.Protect(token)), new MemoryCacheEntryOptions
        {
            SlidingExpiration = TimeSpan.FromMinutes(Math.Clamp(portalOptions.SessionIdleMinutes, 1, 240)),
            AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(8),
        });
    }

    public (EFaturaPortalSession Session, string Token)? Get(Guid tenantId, string? userId = null) =>
        cache.TryGetValue<Entry>(Key(tenantId), out var entry) && entry is not null
            ? (entry.Session, _protector.Unprotect(entry.ProtectedToken))
            : null;

    public void Remove(Guid tenantId, string? userId = null) => cache.Remove(Key(tenantId));

    private static string Key(Guid tenantId) => $"efaturaportal:{tenantId:N}";

    private sealed record Entry(EFaturaPortalSession Session, string ProtectedToken);
}
