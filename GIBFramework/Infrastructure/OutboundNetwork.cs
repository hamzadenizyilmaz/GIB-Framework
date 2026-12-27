using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Primitives;

namespace GIBFramework.Infrastructure;

public sealed record OutboundNetworkSettings(string[] WebhookHosts, string[] SmtpHosts);

public sealed partial class OutboundNetwork : IDisposable
{
    private const int MaxHosts = 200;
    private readonly IHostEnvironment environment;
    private readonly IConfiguration configuration;
    private readonly AppSettingsSync appSettings;
    private readonly string path;
    private readonly string appSettingsPath;
    private readonly object gate = new();
    private readonly IDisposable reloadRegistration;
    private volatile OutboundNetworkSettings current;
    private string lastConfigSignature;

    public OutboundNetwork(OutboundNetworkOptions options, IHostEnvironment environment, IConfiguration configuration, AppSettingsSync appSettings)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(appSettings);
        this.environment = environment;
        this.configuration = configuration;
        this.appSettings = appSettings;
        path = Path.Combine(environment.ContentRootPath, "App_Data", "outbound-network.json");
        appSettingsPath = Path.Combine(environment.ContentRootPath, "appsettings.json");

        var fromConfig = Normalize(new OutboundNetworkSettings(options.WebhookHosts ?? [], options.SmtpHosts ?? []));
        lastConfigSignature = JsonSerializer.Serialize(fromConfig);
        if (Load(path) is { } fromFile && !IsAppSettingsNewerThan(path))
        {
            current = fromFile;
        }
        else
        {
            current = fromConfig;
            if (configuration.GetSection(OutboundNetworkOptions.Section).Exists())
            {
                AtomicFile.WriteJson(path, fromConfig);
                Volatile.Write(ref loadedAtTicks, File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0L);
            }
        }

        reloadRegistration = ChangeToken.OnChange(configuration.GetReloadToken, OnConfigurationReloaded);
    }

    public OutboundNetworkSettings Settings
    {
        get
        {

            if (File.Exists(path) && File.GetLastWriteTimeUtc(path).Ticks > Volatile.Read(ref loadedAtTicks))
            {
                lock (gate)
                {
                    if (File.Exists(path))
                    {
                        var writeTicks = File.GetLastWriteTimeUtc(path).Ticks;
                        if (writeTicks > Volatile.Read(ref loadedAtTicks) && Load(path) is { } fresh)
                        {
                            current = fresh;
                            Volatile.Write(ref loadedAtTicks, writeTicks);
                        }
                    }
                }
            }
            return current;
        }
    }

    private long loadedAtTicks;

    public bool AllowsWebhook(string host) => Allows(host, Settings.WebhookHosts);

    public bool AllowsSmtp(string host) => Allows(host, Settings.SmtpHosts);

    public OutboundNetworkSettings Save(OutboundNetworkSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var next = Normalize(settings);
        lock (gate)
        {
            lastConfigSignature = JsonSerializer.Serialize(next);
            AtomicFile.WriteJson(path, next);
            current = next;
            Volatile.Write(ref loadedAtTicks, File.GetLastWriteTimeUtc(path).Ticks);
            appSettings.SaveOutboundNetwork(next);
        }
        return next;
    }

    private void OnConfigurationReloaded()
    {
        var section = configuration.GetSection(OutboundNetworkOptions.Section);
        if (!section.Exists())
        {
            return;
        }

        try
        {
            var bound = section.Get<OutboundNetworkOptions>() ?? new OutboundNetworkOptions();
            var next = Normalize(new OutboundNetworkSettings(bound.WebhookHosts ?? [], bound.SmtpHosts ?? []));
            var sig = JsonSerializer.Serialize(next);
            lock (gate)
            {
                if (string.Equals(sig, lastConfigSignature, StringComparison.Ordinal))
                {
                    return;
                }

                lastConfigSignature = sig;
                AtomicFile.WriteJson(path, next);
                current = next;
                Volatile.Write(ref loadedAtTicks, File.GetLastWriteTimeUtc(path).Ticks);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private bool IsAppSettingsNewerThan(string file) =>
        File.Exists(appSettingsPath)
        && File.Exists(file)
        && File.GetLastWriteTimeUtc(appSettingsPath) > File.GetLastWriteTimeUtc(file).AddSeconds(2);

    public void Dispose() => reloadRegistration.Dispose();

    public async Task ConnectWebhookAsync(Socket socket, DnsEndPoint endpoint, CancellationToken ct) =>
        await ConnectAsync(socket, endpoint.Host, endpoint.Port, AllowsWebhook(endpoint.Host), ct);

    /// <summary>Firma yöneticisinin yazdığı API adresleri için: iç ağ, yerel ve bulut üstveri adreslerine bağlanılmaz.</summary>
    public SocketsHttpHandler PublicOnlyHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectCallback = async (connection, ct) =>
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await ConnectAsync(socket, connection.DnsEndPoint.Host, connection.DnsEndPoint.Port, allowed: true, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    public async Task ConnectSmtpAsync(Socket socket, string host, int port, CancellationToken ct) =>
        await ConnectAsync(socket, host, port, AllowsSmtp(host), ct);

    private bool Allows(string host, string[] allowed) =>
        environment.IsDevelopment() || allowed.Any(entry => string.Equals(entry, host.Trim().TrimEnd('.'), StringComparison.OrdinalIgnoreCase));

    private OutboundNetworkSettings? Load(string file)
    {
        if (!File.Exists(file)) return null;
        var writeTicks = File.GetLastWriteTimeUtc(file).Ticks;
        var settings = JsonSerializer.Deserialize<OutboundNetworkSettings>(File.ReadAllText(file))
            ?? throw new InvalidOperationException("Dış bağlantı izinleri okunamadı.");
        var normalized = Normalize(settings);
        Volatile.Write(ref loadedAtTicks, writeTicks);
        return normalized;
    }

    private static OutboundNetworkSettings Normalize(OutboundNetworkSettings settings)
    {
        static string[] Clean(string[]? hosts)
        {
            var list = (hosts ?? []).Select(h => (h ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant())
                .Where(h => h.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
            if (list.Length > MaxHosts) throw new InvalidOperationException($"En fazla {MaxHosts} sunucu adı girilebilir.");
            foreach (var host in list)
            {
                if (host.Length > 253 || !HostName().IsMatch(host))
                    throw new InvalidOperationException($"\"{host}\" geçerli bir sunucu adı değil. Yalnızca alan adı yazın (ör. dash.ornek.com); https:// veya yol eklemeyin.");
            }
            return list;
        }

        return new OutboundNetworkSettings(Clean(settings.WebhookHosts), Clean(settings.SmtpHosts));
    }

    [GeneratedRegex(@"^(?=.{1,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9-]{2,63}$|^xn--[a-z0-9.-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex HostName();

    private async Task ConnectAsync(Socket socket, string host, int port, bool allowed, CancellationToken ct)
    {
        if (!allowed)
        {
            throw new InvalidOperationException("Hedef sunucu izin verilen adresler arasında değil. Platform yöneticisi Ayarlar › Güvenlik › Dış bağlantı izinleri sayfasından ekleyebilir.");
        }

        var addresses = await Dns.GetHostAddressesAsync(host, ct);
        if (addresses.Length == 0 || (!environment.IsDevelopment() && addresses.Any(address => !IsPublicAddress(address))))
        {
            throw new InvalidOperationException("Hedef sunucu genel ağ adresine çözümlenemedi.");
        }

        await socket.ConnectAsync(addresses, port, ct);
    }

    private static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] is > 0 and < 224 and not (10 or 127)
                && !(b[0] == 100 && b[1] is >= 64 and <= 127)
                && !(b[0] == 169 && b[1] == 254)
                && !(b[0] == 172 && b[1] is >= 16 and <= 31)
                && !(b[0] == 192 && (b[1] == 168 || (b[1] == 0 && b[2] is 0 or 2)))
                && !(b[0] == 198 && (b[1] is 18 or 19 || (b[1] == 51 && b[2] == 100)))
                && !(b[0] == 203 && b[1] == 0 && b[2] == 113);
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6 && (b[0] & 0xe0) == 0x20
            && !(b[0] == 0x20 && (b[1] == 2 || (b[1] == 1 && ((b[2] == 0 && b[3] == 0) || (b[2] == 0x0d && b[3] == 0xb8)))));
    }
}
