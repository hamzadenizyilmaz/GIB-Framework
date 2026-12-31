using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using GIBFramework.Base.Extensions;
using GIBFramework.DAL;
using GIBFramework.Infrastructure;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Services.Security;

public sealed record SecurityShieldSettings(
    bool OnlyLocalMode,
    bool StrictLoopbackOnly,
    bool AllowPublicInvoiceLinksInOnlyLocal,
    bool AntiWebCopyEnabled,
    bool AutoBanEnabled,
    int AutoBanThreshold,
    int AutoBanMinutes,
    bool BlockExternalFraming,
    bool AllowInternalCopyPaste);

public sealed record SecurityIpBan(
    string IpAddress,
    string Reason,
    string Category,
    int HitCount,
    string? LastPath,
    string? UserAgent,
    bool IsPermanent,
    DateTimeOffset? BannedUntilUtc,
    string CreatedBy,
    DateTimeOffset CreatedAt);

public sealed record BanIpRequest(string IpAddress, string Reason, string Category, bool IsPermanent, int? DurationMinutes);

public sealed class SecurityShieldService
{
    private readonly IServiceScopeFactory scopeFactory;
    private readonly IClock clock;
    private readonly ILogger<SecurityShieldService> logger;
    private readonly string settingsPath;
    private readonly object gate = new();
    private readonly ConcurrentDictionary<string, SecurityIpBan> activeBans = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, StrikeWindow> strikes = new(StringComparer.OrdinalIgnoreCase);
    private volatile SecurityShieldSettings settings;
    private volatile bool bansLoaded;

    private sealed class StrikeWindow
    {
        public DateTimeOffset WindowStart;
        public int Count;
    }

    private readonly ConcurrentDictionary<string, StrikeWindow> velocityWindows = new(StringComparer.OrdinalIgnoreCase);

    private static readonly SecurityShieldSettings DefaultSettings = new(
        OnlyLocalMode: true,
        StrictLoopbackOnly: false,
        AllowPublicInvoiceLinksInOnlyLocal: true,
        AntiWebCopyEnabled: true,
        AutoBanEnabled: true,
        AutoBanThreshold: 12,
        AutoBanMinutes: 1440,
        BlockExternalFraming: true,
        AllowInternalCopyPaste: true);

    public SecurityShieldService(
        IServiceScopeFactory scopeFactory,
        IHostEnvironment host,
        IClock clock,
        ILogger<SecurityShieldService> logger)
    {
        this.scopeFactory = scopeFactory;
        this.clock = clock;
        this.logger = logger;
        settingsPath = Path.Combine(host.ContentRootPath, "App_Data", "security-shield.json");
        settings = LoadSettings() ?? DefaultSettings;
    }

    public SecurityShieldSettings GetSettings() => settings;

    public SecurityShieldSettings SaveSettings(SecurityShieldSettings next, IPAddress? callerIp, bool callerAllowedByIpList = false)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (next.OnlyLocalMode
            && !IsLocalOrLan(callerIp, next.StrictLoopbackOnly)
            && !(callerAllowedByIpList && !next.StrictLoopbackOnly))
        {
            throw new ValidationFailedException("ONLY_LOCAL_LOCKOUT",
                "Bu ayarı yalnızca yerel ağ, localhost veya izin verilen IP listesi üzerinden etkinleştirebilirsiniz; aksi halde kendi bağlantınız kesilir.", []);
        }

        var clamped = next with
        {
            AutoBanThreshold = Math.Clamp(next.AutoBanThreshold, 3, 200),
            AutoBanMinutes = Math.Clamp(next.AutoBanMinutes, 5, 525600),
        };
        lock (gate)
        {
            AtomicFile.WriteJson(settingsPath, clamped);
            settings = clamped;
        }
        return clamped;
    }

    public bool IsLocalOrLan(IPAddress? ip, bool loopbackOnly) => IsPrivateAddress(ip, loopbackOnly);

    public static bool IsPrivateAddress(IPAddress? ip, bool loopbackOnly = false)
    {
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (loopbackOnly) return false;

        var bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && bytes.Length == 4)
        {

            return bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254);
        }

        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal;
    }

    public async Task EnsureLoadedAsync(CancellationToken ct)
    {
        if (bansLoaded) return;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await using var conn = await scope.ServiceProvider.GetRequiredService<SqlConnectionFactory>().OpenSystemAsync(ct);
            await using var cmd = conn.Command("SELECT * FROM dbo.SecurityIpBans");
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var ban = Read(r);
                if (IsStillActive(ban, clock.UtcNow))
                    activeBans[ban.IpAddress] = ban;
            }
            bansLoaded = true;
        }
        catch (SqlException)
        {

        }
    }

    public SecurityIpBan? GetActiveBan(IPAddress? ip)
    {
        var formatted = FormatIp(ip);
        if (formatted is null) return null;
        if (!activeBans.TryGetValue(formatted, out var ban)) return null;
        if (!IsStillActive(ban, clock.UtcNow))
        {
            activeBans.TryRemove(formatted, out _);
            return null;
        }
        return ban;
    }

    public async Task<IReadOnlyList<SecurityIpBan>> ListBansAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await using var conn = await scope.ServiceProvider.GetRequiredService<SqlConnectionFactory>().OpenSystemAsync(ct);
        await using var cmd = conn.Command("SELECT * FROM dbo.SecurityIpBans ORDER BY CreatedAt DESC");
        var list = new List<SecurityIpBan>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(Read(r));
        return list;
    }

    public async Task<SecurityIpBan> BanAsync(
        string rawIp, string reason, string category, bool permanent, int? durationMinutes,
        string? lastPath, string? ua, string actor, CancellationToken ct, IPAddress? callerIp = null)
    {
        if (!IPAddress.TryParse(rawIp?.Trim(), out var parsed))
            throw new ValidationFailedException("IP_INVALID", "Geçersiz IP adresi.", []);

        var ip = FormatIp(parsed)!;
        if (IsLocalOrLan(parsed, loopbackOnly: true))
            throw new ValidationFailedException("SELF_BAN_FORBIDDEN", "Yerel loopback (127.0.0.1 / ::1) adresi yasaklanamaz.", []);

        var callerFormatted = FormatIp(callerIp);
        if (callerFormatted is not null && string.Equals(callerFormatted, ip, StringComparison.OrdinalIgnoreCase))
            throw new ValidationFailedException("SELF_BAN_FORBIDDEN", "Kendi mevcut IP adresinizi yasaklayamazsınız; aksi halde erişiminiz kesilir.", []);
        var now = clock.UtcNow;
        var until = permanent ? (DateTimeOffset?)null : now.AddMinutes(Math.Clamp(durationMinutes ?? settings.AutoBanMinutes, 5, 525600));
        var record = new SecurityIpBan(ip, Truncate(reason, 400)!, Truncate(category, 40)!, 1, Truncate(lastPath, 300), Truncate(ua, 300), permanent, until, Truncate(actor, 100)!, now);
        activeBans[ip] = record;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await using var conn = await scope.ServiceProvider.GetRequiredService<SqlConnectionFactory>().OpenSystemAsync(ct);
            await using var cmd = conn.Command("""
                MERGE dbo.SecurityIpBans WITH (HOLDLOCK) AS t
                USING (SELECT @ip AS IpAddress) AS s ON t.IpAddress = s.IpAddress
                WHEN MATCHED THEN UPDATE SET
                    Reason = @r, Category = @cat, HitCount = t.HitCount + 1, LastPath = COALESCE(@lp, t.LastPath),
                    UserAgent = COALESCE(@ua, t.UserAgent), IsPermanent = @perm, BannedUntilUtc = @until, CreatedBy = @by, CreatedAt = @at
                WHEN NOT MATCHED THEN INSERT (IpAddress, Reason, Category, HitCount, LastPath, UserAgent, IsPermanent, BannedUntilUtc, CreatedBy, CreatedAt)
                    VALUES (@ip, @r, @cat, 1, @lp, @ua, @perm, @until, @by, @at);
                """);
            await cmd.With("@ip", record.IpAddress).With("@r", record.Reason).With("@cat", record.Category)
                .With("@lp", record.LastPath).With("@ua", record.UserAgent).With("@perm", record.IsPermanent)
                .With("@until", record.BannedUntilUtc).With("@by", record.CreatedBy).With("@at", record.CreatedAt)
                .ExecuteNonQueryAsync(ct);
        }
        catch (SqlException ex)
        {
            logger.LogWarning(ex, "IP yasağı veritabanına yazılamadı ({Ip}).", ip);
        }

        return record;
    }

    public async Task<bool> UnbanAsync(string rawIp, CancellationToken ct)
    {
        var ip = IPAddress.TryParse(rawIp?.Trim(), out var parsed) ? FormatIp(parsed) : rawIp?.Trim();
        if (string.IsNullOrWhiteSpace(ip)) return false;
        activeBans.TryRemove(ip, out _);
        strikes.TryRemove(ip, out _);
        await using var scope = scopeFactory.CreateAsyncScope();
        await using var conn = await scope.ServiceProvider.GetRequiredService<SqlConnectionFactory>().OpenSystemAsync(ct);
        await using var cmd = conn.Command("DELETE FROM dbo.SecurityIpBans WHERE IpAddress = @ip");
        return await cmd.With("@ip", ip).ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task RecordStrikeAsync(IPAddress? address, string category, string reason, string? path, string? ua, bool immediateBan, CancellationToken ct)
    {
        var ip = FormatIp(address);
        if (ip is null || IsLocalOrLan(address, loopbackOnly: true)) return;
        if (!settings.AutoBanEnabled) return;

        if (immediateBan)
        {
            await BanAsync(ip, reason, category, permanent: false, settings.AutoBanMinutes, path, ua, "security-shield", ct);
            return;
        }

        var now = clock.UtcNow;
        var win = strikes.GetOrAdd(ip, _ => new StrikeWindow { WindowStart = now, Count = 0 });
        bool trigger;
        lock (win)
        {
            if (now - win.WindowStart > TimeSpan.FromMinutes(2))
            {
                win.WindowStart = now;
                win.Count = 0;
            }
            win.Count++;
            trigger = win.Count >= settings.AutoBanThreshold;
        }

        if (trigger)
        {
            strikes.TryRemove(ip, out _);
            await BanAsync(ip, reason, category, permanent: false, settings.AutoBanMinutes, path, ua, "security-shield", ct);
        }
    }

    public bool CheckVelocityExceeded(IPAddress? address, int maxRequestsPer15Sec = 60)
    {
        var ip = FormatIp(address);
        if (ip is null || IsLocalOrLan(address, loopbackOnly: true)) return false;
        var now = clock.UtcNow;
        var win = velocityWindows.GetOrAdd(ip, _ => new StrikeWindow { WindowStart = now, Count = 0 });
        lock (win)
        {
            if (now - win.WindowStart > TimeSpan.FromSeconds(15))
            {
                win.WindowStart = now;
                win.Count = 0;
            }
            win.Count++;
            return win.Count > maxRequestsPer15Sec;
        }
    }

    private SecurityShieldSettings? LoadSettings()
    {
        try
        {
            return File.Exists(settingsPath)
                ? JsonSerializer.Deserialize<SecurityShieldSettings>(File.ReadAllText(settingsPath))
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    private static bool IsStillActive(SecurityIpBan b, DateTimeOffset now) =>
        b.IsPermanent || b.BannedUntilUtc is null || b.BannedUntilUtc > now;

    private static string? FormatIp(IPAddress? address) =>
        (address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4() : address)?.ToString();

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? value : value.Length <= max ? value : value[..max];

    private static SecurityIpBan Read(SqlDataReader r) => new(
        r.Get<string>("IpAddress"),
        r.Get<string>("Reason"),
        r.Get<string>("Category"),
        r.Get<int>("HitCount"),
        r.GetNullableString("LastPath"),
        r.GetNullableString("UserAgent"),
        r.Get<bool>("IsPermanent"),
        r.GetNullableDateTimeOffset("BannedUntilUtc"),
        r.Get<string>("CreatedBy"),
        r.Get<DateTimeOffset>("CreatedAt"));
}
