using System.Net;
using GIBFramework.Services.Security;

namespace GIBFramework.Middleware;

public sealed partial class UntrustedProxyMonitor(IClock clock, ILogger<UntrustedProxyMonitor> logger)
{
    private const string ItemKey = "UntrustedProxyClient";
    private static readonly TimeSpan LogInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan WarningLifetime = TimeSpan.FromHours(24);
    private long _lastSeen;
    private long _lastLogged;

    public bool Active => Interlocked.Read(ref _lastSeen) is var seen and > 0
        && clock.UtcNow - DateTimeOffset.FromUnixTimeSeconds(seen) < WarningLifetime;

    public void Inspect(HttpContext context, Func<IPAddress, bool> isTrusted)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(isTrusted);
        var header = context.Request.Headers["CF-Connecting-IP"].ToString() is { Length: > 0 } cloudflare
            ? cloudflare
            : context.Request.Headers["X-Forwarded-For"].ToString();
        if (header.Length == 0 || context.Connection.RemoteIpAddress is not { } peer || !SecurityShieldService.IsPrivateAddress(peer) || isTrusted(peer))
        {
            return;
        }

        context.Items[ItemKey] = IPAddress.TryParse(header.Split(',')[^1].Trim(), out var client) ? client : IPAddress.None;
        var now = clock.UtcNow.ToUnixTimeSeconds();
        Interlocked.Exchange(ref _lastSeen, now);
        var logged = Interlocked.Read(ref _lastLogged);
        if (now - logged >= (long)LogInterval.TotalSeconds && Interlocked.CompareExchange(ref _lastLogged, now, logged) == logged)
        {
            Log.Untrusted(logger, IpAccessPolicy.FormatAddress(peer));
        }
    }

    public static bool IsViaUntrustedProxy(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.ContainsKey(ItemKey);
    }

    public static IPAddress? ClientAddress(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.TryGetValue(ItemKey, out var client) ? (IPAddress?)client : context.Connection.RemoteIpAddress;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "{Proxy} adresindeki ters vekil tanımlı değil. IP kuralları ve hız sınırları doğru çalışmaz. ReverseProxy:KnownProxies veya ReverseProxy:KnownNetworks ayarına vekilinizi ekleyin.")]
        public static partial void Untrusted(ILogger logger, string? proxy);
    }
}
