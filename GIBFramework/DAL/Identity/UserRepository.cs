using System.Collections.Concurrent;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using GIBFramework.Base.Extensions;
using GIBFramework.Models.Identity;

namespace GIBFramework.DAL.Identity;

public interface IUserRepository
{
    Task<UserAccount?> FindByCodeAsync(string userCode, CancellationToken cancellationToken);

    Task<UserAccount?> GetAsync(Guid id, Guid? tenantId, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserAccount>> ListAsync(Guid? tenantId, CancellationToken cancellationToken);

    Task<bool> AnyAsync(CancellationToken cancellationToken);

    Task InsertAsync(UserAccount user, CancellationToken cancellationToken);

    Task UpdateAsync(UserAccount user, CancellationToken cancellationToken);

    Task<Guid?> GetSecurityStampAsync(string userCode, CancellationToken cancellationToken, string? excludedTenantTaxId = null);
}

public sealed class UserRepository(SqlConnectionFactory connections, IMemoryCache cache) : IUserRepository
{
    private static readonly TimeSpan StampCacheTtl = TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<string, byte> _excludedKeys = new(StringComparer.Ordinal);

    private sealed record CachedStamp(Guid? Value);
    public async Task<UserAccount?> FindByCodeAsync(string userCode, CancellationToken cancellationToken)
    {
        await using var conn = await connections.OpenSystemAsync(cancellationToken);
        await using var cmd = conn.Command("SELECT * FROM dbo.Users WHERE UserCode = @c");
        cmd.With("@c", Normalize(userCode));
        return (await ReadAsync(cmd, cancellationToken)).FirstOrDefault();
    }

    public async Task<UserAccount?> GetAsync(Guid id, Guid? tenantId, CancellationToken cancellationToken)
    {
        await using var conn = tenantId is { } t ? await connections.OpenForTenantAsync(t, cancellationToken) : await connections.OpenSystemAsync(cancellationToken);
        await using var cmd = conn.Command("SELECT * FROM dbo.Users WHERE Id = @id AND (@tenant IS NULL OR TenantId = @tenant)");
        cmd.With("@id", id).With("@tenant", tenantId);
        return (await ReadAsync(cmd, cancellationToken)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<UserAccount>> ListAsync(Guid? tenantId, CancellationToken cancellationToken)
    {
        await using var conn = tenantId is { } t ? await connections.OpenForTenantAsync(t, cancellationToken) : await connections.OpenSystemAsync(cancellationToken);
        await using var cmd = conn.Command("SELECT * FROM dbo.Users WHERE @t IS NULL OR TenantId = @t ORDER BY UserCode");
        cmd.With("@t", tenantId);
        return await ReadAsync(cmd, cancellationToken);
    }

    public async Task<bool> AnyAsync(CancellationToken cancellationToken)
    {
        await using var conn = await connections.OpenSystemAsync(cancellationToken);
        await using var cmd = conn.Command("SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Users) THEN 1 ELSE 0 END");
        return (int)(await cmd.ExecuteScalarAsync(cancellationToken))! == 1;
    }

    public async Task InsertAsync(UserAccount user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        await using var conn = user.TenantId is { } t ? await connections.OpenForTenantAsync(t, cancellationToken) : await connections.OpenSystemAsync(cancellationToken);
        await InsertCoreAsync(user, conn, null, cancellationToken);
    }

    internal static async Task InsertCoreAsync(UserAccount user, SqlConnection conn, SqlTransaction? transaction, CancellationToken cancellationToken)
    {
        await using var cmd = conn.Command("""
            INSERT dbo.Users (Id, TenantId, UserCode, DisplayName, Email, Phone, PasswordHash, RolesCsv, IsActive, MustChangePassword, FailedLoginCount,
                              LockoutUntil, TotpSecretProtected, TotpEnabled, TotpLastStep, SecurityStamp, CreatedAt, UpdatedAt, LastLoginAt)
            VALUES (@id, @t, @c, @n, @e, @ph, @h, @r, @a, @m, @f, @l, @ts, @te, @tl, @s, @ca, @ua, @ll)
            """, transaction);
        Bind(cmd, user);
        try
        {
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("USER_EXISTS", $"'{user.UserCode}' kullanıcı kodu zaten kullanılıyor.");
        }
    }

    public async Task UpdateAsync(UserAccount user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        await using var conn = user.TenantId is { } t ? await connections.OpenForTenantAsync(t, cancellationToken) : await connections.OpenSystemAsync(cancellationToken);
        await using var cmd = conn.Command("""
            UPDATE dbo.Users SET TenantId = @t, DisplayName = @n, Email = @e, Phone = @ph, PasswordHash = @h, RolesCsv = @r, IsActive = @a,
                   MustChangePassword = @m, FailedLoginCount = @f, LockoutUntil = @l, TotpSecretProtected = @ts, TotpEnabled = @te,
                   TotpLastStep = @tl, SecurityStamp = @s, UpdatedAt = @ua, LastLoginAt = @ll
             OUTPUT inserted.RowVersion
             WHERE Id = @id AND UserCode = @c AND RowVersion = @rv AND (TenantId = @t OR (TenantId IS NULL AND @t IS NULL))
            """);
        Bind(cmd, user);
        user.RowVersion = await cmd.With("@rv", user.RowVersion).ExecuteScalarAsync(cancellationToken) as byte[]
            ?? throw new ConflictException("USER_CONCURRENCY", "Kullanıcı bilgileri değişti. İşlemi yeniden deneyin.");
        InvalidateStamp(user.UserCode);
    }

    public async Task<Guid?> GetSecurityStampAsync(string userCode, CancellationToken cancellationToken, string? excludedTenantTaxId = null)
    {
        var norm = Normalize(userCode);
        var suffix = excludedTenantTaxId ?? "*";
        _excludedKeys.TryAdd(suffix, 0);
        var key = StampKey(norm, suffix);
        if (cache.TryGetValue<CachedStamp>(key, out var cached) && cached is not null)
        {
            return cached.Value;
        }

        await using var conn = await connections.OpenSystemAsync(cancellationToken);
        await using var cmd = conn.Command("""
            SELECT u.SecurityStamp FROM dbo.Users u LEFT JOIN dbo.Tenants t ON t.Id = u.TenantId
            WHERE u.UserCode = @c AND u.IsActive = 1
              AND (u.TenantId IS NULL OR (t.IsActive = 1 AND (@excluded IS NULL OR t.TaxId <> @excluded)))
            """);
        var stamp = (Guid?)await cmd.With("@c", norm).With("@excluded", excludedTenantTaxId).ExecuteScalarAsync(cancellationToken);
        cache.Set(key, new CachedStamp(stamp), StampCacheTtl);
        return stamp;
    }

    private void InvalidateStamp(string userCode)
    {
        var norm = Normalize(userCode);
        cache.Remove(StampKey(norm, "*"));
        foreach (var suffix in _excludedKeys.Keys)
        {
            cache.Remove(StampKey(norm, suffix));
        }
    }

    private static string StampKey(string normalizedUserCode, string suffix) => $"ustamp:{normalizedUserCode}:{suffix}";

    public static string Normalize(string userCode) => (userCode ?? string.Empty).Trim().ToLowerInvariant();

    private static void Bind(SqlCommand cmd, UserAccount u) =>
        cmd.With("@id", u.Id).With("@t", u.TenantId).With("@c", Normalize(u.UserCode)).With("@n", u.DisplayName).With("@e", u.Email).With("@ph", u.Phone)
            .With("@h", u.PasswordHash).With("@r", string.Join(',', u.Roles)).With("@a", u.IsActive).With("@m", u.MustChangePassword)
            .With("@f", u.FailedLoginCount).With("@l", u.LockoutUntil).With("@ts", u.TotpSecretProtected).With("@te", u.TotpEnabled)
            .With("@tl", u.TotpLastStep).With("@s", u.SecurityStamp).With("@ca", u.CreatedAt).With("@ua", u.UpdatedAt).With("@ll", u.LastLoginAt);

    private static async Task<List<UserAccount>> ReadAsync(SqlCommand cmd, CancellationToken cancellationToken)
    {
        var list = new List<UserAccount>();
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            list.Add(new UserAccount
            {
                Id = r.Get<Guid>("Id"),
                RowVersion = r.Get<byte[]>("RowVersion"),
                TenantId = r.IsDBNull(r.GetOrdinal("TenantId")) ? null : r.Get<Guid>("TenantId"),
                UserCode = r.Get<string>("UserCode"),
                DisplayName = r.Get<string>("DisplayName"),
                Email = r.GetNullableString("Email"),
                Phone = r.GetNullableString("Phone"),
                PasswordHash = r.Get<string>("PasswordHash"),
                Roles = [.. r.Get<string>("RolesCsv").Split(',', StringSplitOptions.RemoveEmptyEntries)],
                IsActive = r.Get<bool>("IsActive"),
                MustChangePassword = r.Get<bool>("MustChangePassword"),
                FailedLoginCount = r.Get<int>("FailedLoginCount"),
                LockoutUntil = r.GetNullableDateTimeOffset("LockoutUntil"),
                TotpSecretProtected = r.GetNullableString("TotpSecretProtected"),
                TotpEnabled = r.Get<bool>("TotpEnabled"),
                TotpLastStep = r.IsDBNull(r.GetOrdinal("TotpLastStep")) ? null : r.Get<long>("TotpLastStep"),
                SecurityStamp = r.Get<Guid>("SecurityStamp"),
                CreatedAt = r.Get<DateTimeOffset>("CreatedAt"),
                UpdatedAt = r.Get<DateTimeOffset>("UpdatedAt"),
                LastLoginAt = r.GetNullableDateTimeOffset("LastLoginAt"),
            });
        }

        return list;
    }
}
