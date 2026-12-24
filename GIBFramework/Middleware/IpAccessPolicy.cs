using System.Net;
using System.Collections.Concurrent;
using System.Text.Json;
using GIBFramework.Infrastructure;
using Microsoft.Extensions.Primitives;

namespace GIBFramework.Middleware;

public sealed record IpAccessSettings(bool Enabled, string[] Allow, string[] Deny);

public sealed class IpAccessPolicy : IDisposable
{
    private readonly IConfiguration config;
    private readonly AppSettingsSync appSettings;
    private readonly string path;
    private readonly string appSettingsPath;
    private readonly string tenantDirectory;
    private readonly object gate = new();
    private readonly IDisposable reloadRegistration;
    private volatile Snapshot current;
    private string lastConfigSignature;
    private readonly ConcurrentDictionary<Guid, Snapshot> tenants = new();
    private static readonly Snapshot Disabled = Compile(new IpAccessSettings(false, [], []));

    public IpAccessPolicy(IConfiguration config, IHostEnvironment host, AppSettingsSync appSettings)
    {
        this.config = config;
        this.appSettings = appSettings;
        path = Path.Combine(host.ContentRootPath, "App_Data", "ip-access.json");
        appSettingsPath = Path.Combine(host.ContentRootPath, "appsettings.json");
        tenantDirectory = Path.Combine(host.ContentRootPath, "App_Data", "tenant-ip-access");
        var fromConfig = ReadFromConfig(config);
        lastConfigSignature = JsonSerializer.Serialize(fromConfig.Settings);
        if (Load(path) is { } fromFile && !(config.GetSection("IpAccess").Exists() && IsAppSettingsNewerThan(path)))
        {
            current = fromFile;
        }
        else
        {
            current = fromConfig;
            if (config.GetSection("IpAccess").Exists())
            {
                AtomicFile.WriteJson(path, fromConfig.Settings);
            }
        }

        reloadRegistration = ChangeToken.OnChange(config.GetReloadToken, OnConfigurationReloaded);
    }

    public IpAccessSettings GetSettings(Guid? tenantId) => GetSnapshot(tenantId).Settings;
    public bool Allows(IPAddress? address, Guid? tenantId = null) => RejectionReason(address, tenantId) is null;
    public bool IsExplicitlyAllowed(IPAddress? address, Guid? tenantId = null) => GetSnapshot(tenantId).IsExplicitlyAllowed(address);
    public string? RejectionReason(IPAddress? address, Guid? tenantId = null) => GetSnapshot(tenantId).RejectionReason(address);
    public static string? FormatAddress(IPAddress? address) =>
        (address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4() : address)?.ToString();
    public IpAccessSettings Save(Guid? tenantId, IpAccessSettings settings, IPAddress? caller)
    {
        var next = Compile(settings);
        if (next.RejectionReason(caller) is not null) throw new InvalidOperationException("Bu ayar mevcut IP adresinizin erişimini kapatır.");
        lock (gate)
        {
            var destination = tenantId is { } id ? TenantPath(id) : path;
            if (tenantId is null)
            {
                lastConfigSignature = JsonSerializer.Serialize(next.Settings);
            }
            AtomicFile.WriteJson(destination, next.Settings);
            if (tenantId is { } tenant) tenants[tenant] = next;
            else
            {
                current = next;
                appSettings.SaveIpAccess(next.Settings);
            }
        }
        return next.Settings;
    }

    private void OnConfigurationReloaded()
    {
        if (!config.GetSection("IpAccess").Exists())
        {
            return;
        }

        try
        {
            var fresh = ReadFromConfig(config);
            var sig = JsonSerializer.Serialize(fresh.Settings);
            lock (gate)
            {
                if (string.Equals(sig, lastConfigSignature, StringComparison.Ordinal))
                {
                    return;
                }

                lastConfigSignature = sig;
                AtomicFile.WriteJson(path, fresh.Settings);
                current = fresh;
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static Snapshot ReadFromConfig(IConfiguration configuration)
    {
        var allow = configuration.GetSection("IpAccess:Allow").Get<string[]>() ?? [];
        var deny = configuration.GetSection("IpAccess:Deny").Get<string[]>() ?? [];
        var enabled = configuration.GetValue<bool?>("IpAccess:Enabled") ?? (allow.Length + deny.Length > 0);
        return Compile(new IpAccessSettings(enabled, allow, deny));
    }

    private bool IsAppSettingsNewerThan(string file) =>
        File.Exists(appSettingsPath)
        && File.Exists(file)
        && File.GetLastWriteTimeUtc(appSettingsPath) > File.GetLastWriteTimeUtc(file).AddSeconds(2);

    public void Dispose() => reloadRegistration.Dispose();

    private Snapshot GetSnapshot(Guid? tenantId) =>
        tenantId is { } id ? tenants.GetOrAdd(id, key => Load(TenantPath(key)) ?? Disabled) : current;

    private string TenantPath(Guid tenantId) => Path.Combine(tenantDirectory, $"{tenantId:N}.json");

    private static Snapshot? Load(string file) => File.Exists(file)
        ? Compile(JsonSerializer.Deserialize<IpAccessSettings>(File.ReadAllText(file)) ?? throw new InvalidOperationException("IP ayarları okunamadı."))
        : null;

    private static Snapshot Compile(IpAccessSettings settings)
    {
        if (settings.Allow is null || settings.Deny is null)
            throw new InvalidOperationException("İzin ve engel listeleri boş olamaz.");

        var rawAllow = settings.Allow.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToArray();
        var rawDeny = settings.Deny.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToArray();
        if (rawAllow.Length + rawDeny.Length > 256)
            throw new InvalidOperationException("En fazla 256 IP adresi veya ağ girilebilir.");

        var allowParsed = rawAllow.Select(Parse).GroupBy(x => x.Canonical, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToArray();
        var denyParsed = rawDeny.Select(Parse).GroupBy(x => x.Canonical, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToArray();

        var normalized = new IpAccessSettings(
            settings.Enabled,
            allowParsed.Select(x => x.Canonical).ToArray(),
            denyParsed.Select(x => x.Canonical).ToArray());
        return new Snapshot(normalized, allowParsed.Select(x => x.Network).ToArray(), denyParsed.Select(x => x.Network).ToArray());
    }

    private static (System.Net.IPNetwork Network, string Canonical) Parse(string value)
    {
        var slash = value.IndexOf('/');
        if (slash >= 0)
        {
            var ipPart = value[..slash].Trim();
            var prefixPart = value[(slash + 1)..].Trim();
            if (!IPAddress.TryParse(ipPart, out var addr) || !int.TryParse(prefixPart, System.Globalization.CultureInfo.InvariantCulture, out var prefix))
                throw new InvalidOperationException($"IP adresi veya CIDR aralığı geçersiz: {value}");

            if (addr.IsIPv4MappedToIPv6)
            {
                addr = addr.MapToIPv4();
                if (prefix >= 96) prefix -= 96;
            }

            var maxPrefix = addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128;
            if (prefix <= 0 || prefix > maxPrefix)
                throw new InvalidOperationException(prefix == 0
                    ? $"/0 öneki tüm interneti kapsadığı için kullanılamaz ({value}). Kısıtlamayı kapatmak için anahtarı devre dışı bırakın."
                    : $"CIDR öneki 1–{maxPrefix} arasında olmalıdır: {value}");

            var masked = MaskAddress(addr, prefix);
            var net = new System.Net.IPNetwork(masked, prefix);
            return (net, $"{masked}/{prefix}");
        }

        if (!IPAddress.TryParse(value, out var address))
            throw new InvalidOperationException($"IP adresi veya CIDR aralığı geçersiz: {value}");
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var hostPrefix = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128;
        return (new System.Net.IPNetwork(address, hostPrefix), address.ToString());
    }

    private static IPAddress MaskAddress(IPAddress address, int prefixLength)
    {
        var bytes = address.GetAddressBytes();
        var fullBytes = prefixLength / 8;
        var remBits = prefixLength % 8;
        for (var i = 0; i < bytes.Length; i++)
        {
            if (i < fullBytes) continue;
            if (i == fullBytes && remBits > 0)
                bytes[i] = (byte)(bytes[i] & (0xFF << (8 - remBits)));
            else
                bytes[i] = 0;
        }
        return new IPAddress(bytes);
    }

    private sealed record Snapshot(IpAccessSettings Settings, System.Net.IPNetwork[] Allow, System.Net.IPNetwork[] Deny)
    {
        public string? RejectionReason(IPAddress? address)
        {
            if (!Settings.Enabled) return null;
            if (address?.IsIPv4MappedToIPv6 == true) address = address.MapToIPv4();
            if (address is null) return Allow.Length + Deny.Length == 0 ? null : "missingAddress";
            if (Deny.Any(network => network.Contains(address))) return "denyList";
            return Allow.Length == 0 || Allow.Any(network => network.Contains(address)) ? null : "allowList";
        }

        public bool IsExplicitlyAllowed(IPAddress? address)
        {
            if (!Settings.Enabled || Allow.Length == 0 || address is null) return false;
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            if (Deny.Any(network => network.Contains(address))) return false;
            return Allow.Any(network => network.Contains(address));
        }
    }
}
