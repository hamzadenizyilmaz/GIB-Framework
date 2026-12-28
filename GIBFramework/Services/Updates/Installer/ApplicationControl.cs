using System.Net;
using System.Net.Sockets;

namespace GIBFramework.Services.Updates.Installer;

public interface IApplicationControl
{
    void EnsureAvailable(Guid jobId);

    Task StopAsync(Guid jobId, CancellationToken ct);

    Task StartAsync(Guid jobId, CancellationToken ct);
}

public interface IHealthProbe
{
    Task<string?> CheckAsync(CancellationToken ct);
}

public sealed class AppOfflineControl(string siteRoot, TimeSpan timeout) : IApplicationControl
{
    public const string FileName = "app_offline.htm";
    private static readonly string[] Locked = ["GIBFramework.dll", "GIBFramework.exe"];
    private readonly string _path = Path.Combine(siteRoot, FileName);

    public void EnsureAvailable(Guid jobId)
    {
        if (File.Exists(_path) && !IsOurs(jobId))
            throw new UpdateException("UPDATE_FOREIGN_MAINTENANCE", "Web kökünde başka bir bakım işaretinin app_offline.htm dosyası var. Kurulum başlatılmadı.");
    }

    public async Task StopAsync(Guid jobId, CancellationToken ct)
    {
        EnsureAvailable(jobId);
        await File.WriteAllTextAsync(_path, $"""
            <!doctype html><html lang="tr"><!-- {Mark(jobId)} --><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta http-equiv="refresh" content="10">
            <title>Güncelleme sürüyor</title><body style="margin:0;min-height:100vh;display:grid;place-items:center;background:#f7f3ec;color:#1c3934;font:1rem system-ui"><main style="padding:2rem;max-width:32rem">
            <h1>Güncelleme sürüyor</h1><p>GIB Framework birkaç dakika içinde yeniden açılacak. Bu sayfa kendiliğinden yenilenir.</p></main></body></html>
            """, ct);
        var deadline = DateTime.UtcNow + timeout;
        while (Locked.Select(f => Path.Combine(siteRoot, f)).Any(InUse))
        {
            if (DateTime.UtcNow >= deadline) throw new UpdateException("UPDATE_STOP_TIMEOUT", "Uygulama süresinde kapanmadı; program dosyaları hâlâ kullanımda.");
            await Task.Delay(250, ct);
        }
    }

    public Task StartAsync(Guid jobId, CancellationToken ct)
    {
        if (File.Exists(_path) && IsOurs(jobId)) File.Delete(_path);
        return Task.CompletedTask;
    }

    private bool IsOurs(Guid jobId) => File.ReadAllText(_path).Contains(Mark(jobId), StringComparison.Ordinal);

    private static string Mark(Guid jobId) => $"gibframework-update:{jobId:N}";

    private static bool InUse(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }
}

public sealed class HttpHealthProbe : IHealthProbe, IDisposable
{
    private readonly HttpClient _client;

    public HttpHealthProbe(UpdaterConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false };
        if (config.ConnectTo is { } address)
        {
            var target = IPAddress.Parse(address);
            handler.ConnectCallback = async (context, ct) =>
            {
                var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(target, context.DnsEndPoint.Port), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            };
        }

        _client = new HttpClient(handler) { BaseAddress = new Uri(config.HealthUrl), Timeout = TimeSpan.FromSeconds(20) };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("GIBFramework-Updater");
    }

    public async Task<string?> CheckAsync(CancellationToken ct)
    {
        try
        {
            using var live = await _client.GetAsync("/health", ct);
            if (live.StatusCode != HttpStatusCode.OK) return "UPDATE_HEALTH_FAILED";
            using var ready = await _client.GetAsync("/health/ready", ct);
            return ready.StatusCode == HttpStatusCode.OK ? null : "UPDATE_NOT_READY";
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return "UPDATE_HEALTH_FAILED";
        }
    }

    public void Dispose() => _client.Dispose();
}
