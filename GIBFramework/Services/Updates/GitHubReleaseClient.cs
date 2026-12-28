using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace GIBFramework.Services.Updates;

public sealed record UpdateSource(Uri Api, Uri Downloads, IReadOnlySet<string> RedirectHosts)
{
    private const string Repository = "hamzadenizyilmaz/GIB-Framework";

    public static UpdateSource GitHub { get; } = new(
        new Uri($"https://api.github.com/repos/{Repository}/"),
        new Uri($"https://github.com/{Repository}/releases/download/"),
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "objects.githubusercontent.com", "release-assets.githubusercontent.com" });

    public static UpdateSource Development(string url, IHostEnvironment host) =>
        host.IsDevelopment() && Uri.TryCreate(url, UriKind.Absolute, out var root) && root.IsLoopback && root.Scheme == Uri.UriSchemeHttp
            ? new UpdateSource(new Uri(root, "/api/"), new Uri(root, "/downloads/"), new HashSet<string>())
            : throw new UpdateException("UPDATE_CONFIG_INVALID", "Updates:DevelopmentSourceUrl yalnız Development ortamında ve yerel HTTP adresinde kullanılabilir.");

    public Uri AssetUrl(string tag, string asset) => new(Downloads, $"{Uri.EscapeDataString(tag)}/{Uri.EscapeDataString(asset)}");

    public bool AllowsRedirect(Uri target) => target.Scheme == Uri.UriSchemeHttps && target.IsDefaultPort && target.UserInfo.Length == 0 && RedirectHosts.Contains(target.IdnHost);
}

public sealed record ReleaseAsset(string Name, long Size, bool Uploaded, string DownloadUrl);

public sealed record ReleaseInfo(long Id, string Tag, bool Prerelease, bool Draft, string? Name, string? Notes, DateTimeOffset? PublishedAt, IReadOnlyList<ReleaseAsset> Assets);

public sealed record ReleaseQueryResult(IReadOnlyList<ReleaseInfo>? Releases, string? ETag);

public sealed class UpdateSourceException(string code, string message, bool transient, DateTimeOffset? retryAt = null, Exception? inner = null) : Exception(message, inner)
{
    public string Code { get; } = code;
    public bool Transient { get; } = transient;
    public DateTimeOffset? RetryAt { get; } = retryAt;
}

public sealed class GitHubReleaseClient(IHttpClientFactory http, UpdateEnvironment environment, IClock clock)
{
    public const string HttpClientName = "GitHubReleases";
    private const int MaxNotes = 20_000;
    private const int MaxPages = 5;
    private const int MaxRedirects = 5;
    private const int MaxJsonBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(15);

    internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

    private UpdateSource Source => environment.Source;

    public async Task<ReleaseQueryResult> QueryAsync(bool includePrereleases, string? etag, CancellationToken ct)
    {
        if (!includePrereleases)
        {
            var (json, tag) = await GetJsonAsync(new Uri(Source.Api, "releases/latest"), etag, ct);
            using (json) return new ReleaseQueryResult(json is null ? null : [Parse(json.RootElement)], tag);
        }

        var releases = new List<ReleaseInfo>();
        string? firstTag = null;
        for (var page = 1; page <= MaxPages; page++)
        {
            var (json, tag) = await GetJsonAsync(new Uri(Source.Api, $"releases?per_page=100&page={page}"), page == 1 ? etag : null, ct);
            using (json)
            {
                if (json is null) return new ReleaseQueryResult(null, tag);
                if (json.RootElement.ValueKind != JsonValueKind.Array) throw Invalid();
                releases.AddRange(json.RootElement.EnumerateArray().Select(Parse));
                firstTag = page == 1 ? tag : null;
                if (json.RootElement.GetArrayLength() < 100) break;
            }
        }

        return new ReleaseQueryResult(releases, firstTag);
    }

    public async Task<string> ResolveTagCommitAsync(string tag, CancellationToken ct)
    {
        var url = new Uri(Source.Api, "git/ref/tags/" + Uri.EscapeDataString(tag));
        for (var depth = 0; depth < 4; depth++)
        {
            var (json, _) = await GetJsonAsync(url, null, ct);
            using (json)
            {
                try
                {
                    var target = json!.RootElement.GetProperty("object");
                    var sha = target.GetProperty("sha").GetString();
                    if (sha is not { Length: 40 } || !sha.All(char.IsAsciiHexDigitLower)) throw Invalid();
                    if (target.GetProperty("type").GetString() == "commit") return sha;
                    url = new Uri(Source.Api, "git/tags/" + sha);
                }
                catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
                {
                    throw Invalid(ex);
                }
            }
        }

        throw Invalid();
    }

    public async Task<byte[]> DownloadSmallAsync(string tag, string asset, int maxBytes, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(MetadataTimeout);
        return await MapErrorsAsync(async token =>
        {
            using var response = await OpenAssetAsync(tag, asset, token);
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            using var buffer = new MemoryStream();
            await CopyAsync(stream, buffer, maxBytes, null, token);
            return buffer.ToArray();
        }, deadline.Token, ct);
    }

    public Task DownloadPackageAsync(string tag, string asset, long size, string destination, IProgress<long> progress, CancellationToken ct) =>
        MapErrorsAsync(async token =>
        {
            using var response = await OpenAssetAsync(tag, asset, token);
            if (response.Content.Headers.ContentLength is { } length && length != size)
                throw new UpdateException("UPDATE_PACKAGE_SIZE", "İndirilen dosyanın boyutu imzalı tanımla uyuşmuyor.");
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            await using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
            await CopyAsync(stream, file, size, progress, token);
            if (file.Length != size) throw new UpdateSourceException("UPDATE_DOWNLOAD_INTERRUPTED", "Paket indirmesi yarıda kesildi.", transient: true);
            return true;
        }, ct, ct);

    private static async Task CopyAsync(Stream source, Stream target, long limit, IProgress<long>? progress, CancellationToken ct)
    {
        var buffer = new byte[1 << 16];
        long total = 0;
        while (true)
        {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
            idle.CancelAfter(TimeSpan.FromMinutes(1));
            int read;
            try
            {
                read = await source.ReadAsync(buffer, idle.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new UpdateSourceException("UPDATE_SOURCE_TIMEOUT", "İndirme sırasında veri akışı durdu.", transient: true);
            }

            if (read == 0) return;
            if ((total += read) > limit) throw new UpdateException("UPDATE_PACKAGE_SIZE", "İndirilen dosya izin verilen boyutu aşıyor.");
            await target.WriteAsync(buffer.AsMemory(0, read), ct);
            progress?.Report(total);
        }
    }

    private async Task<HttpResponseMessage> OpenAssetAsync(string tag, string asset, CancellationToken ct)
    {
        var client = http.CreateClient(HttpClientName);
        var url = Source.AssetUrl(tag, asset);
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/octet-stream");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if (response.StatusCode is HttpStatusCode.Found or HttpStatusCode.Moved or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect
                    && response.Headers.Location is { } location)
                {
                    var next = location.IsAbsoluteUri ? location : new Uri(url, location);
                    if (hop >= MaxRedirects || !Source.AllowsRedirect(next))
                        throw new UpdateException("UPDATE_REDIRECT_REJECTED", "Paket indirmesi beklenmeyen bir adrese yönlendirildi.");
                    url = next;
                    continue;
                }

                throw Failure(response);
            }
        }
    }

    private async Task<(JsonDocument? Json, string? ETag)> GetJsonAsync(Uri url, string? etag, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(MetadataTimeout);
                return await MapErrorsAsync(async token =>
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    if (etag is not null) request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(etag));
                    using var response = await http.CreateClient(HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                    if (response.StatusCode == HttpStatusCode.NotModified && etag is not null) return ((JsonDocument?)null, etag);
                    if (response.StatusCode != HttpStatusCode.OK) throw Failure(response);
                    await using var stream = await response.Content.ReadAsStreamAsync(token);
                    using var buffer = new MemoryStream();
                    await CopyAsync(stream, buffer, MaxJsonBytes, null, token);
                    return (JsonDocument.Parse(buffer.ToArray()), response.Headers.ETag?.ToString());
                }, deadline.Token, ct);
            }
            catch (UpdateSourceException ex) when (ex.Transient && ex.RetryAt is null && attempt < 2)
            {
                await Delay(TimeSpan.FromSeconds(2 << attempt), ct);
            }
        }
    }

    private UpdateSourceException Failure(HttpResponseMessage response)
    {
        var headers = response.Headers;
        DateTimeOffset? retryAt = headers.RetryAfter?.Delta is { } delta ? clock.UtcNow + delta : headers.RetryAfter?.Date;
        var exhausted = Header(headers, "X-RateLimit-Remaining") == "0";
        if (retryAt is null && exhausted && long.TryParse(Header(headers, "X-RateLimit-Reset"), out var reset) && reset is > 0 and < 253402300800) retryAt = DateTimeOffset.FromUnixTimeSeconds(reset);
        return response.StatusCode switch
        {
            HttpStatusCode.TooManyRequests => new("UPDATE_SOURCE_RATE_LIMITED", "GitHub istek sınırı doldu.", false, retryAt ?? clock.UtcNow.AddMinutes(15)),
            HttpStatusCode.Forbidden when exhausted || retryAt is not null => new("UPDATE_SOURCE_RATE_LIMITED", "GitHub istek sınırı doldu.", false, retryAt),
            HttpStatusCode.Forbidden => new("UPDATE_SOURCE_FORBIDDEN", "GitHub isteği reddetti.", false),
            HttpStatusCode.NotFound => new("UPDATE_SOURCE_NOT_FOUND", "GitHub'da yayın veya dosya bulunamadı.", false),
            >= HttpStatusCode.InternalServerError => new("UPDATE_SOURCE_UNAVAILABLE", $"GitHub geçici olarak yanıt vermiyor (HTTP {(int)response.StatusCode}).", true, retryAt),
            _ => new("UPDATE_SOURCE_INVALID", $"GitHub beklenmeyen bir yanıt verdi (HTTP {(int)response.StatusCode}).", false),
        };
    }

    private static string? Header(HttpResponseHeaders headers, string name) => headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static async Task<T> MapErrorsAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken token, CancellationToken caller)
    {
        try
        {
            return await action(token);
        }
        catch (OperationCanceledException ex) when (!caller.IsCancellationRequested)
        {
            throw new UpdateSourceException("UPDATE_SOURCE_TIMEOUT", "GitHub zamanında yanıt vermedi.", true, inner: ex);
        }
        catch (JsonException ex)
        {
            throw Invalid(ex);
        }
        catch (HttpRequestException ex)
        {
            throw ex.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => new UpdateSourceException("UPDATE_SOURCE_DNS", "GitHub adresi çözümlenemedi. Sunucunun DNS ayarını denetleyin.", true, inner: ex),
                HttpRequestError.SecureConnectionError => new UpdateSourceException("UPDATE_SOURCE_TLS", "GitHub ile güvenli bağlantı kurulamadı.", false, inner: ex),
                _ => new UpdateSourceException("UPDATE_SOURCE_NETWORK", "GitHub'a ulaşılamadı.", true, inner: ex),
            };
        }
        catch (IOException ex) when (ex is not (FileNotFoundException or DirectoryNotFoundException) && ex.HResult is not unchecked((int)0x80070070))
        {
            throw new UpdateSourceException("UPDATE_DOWNLOAD_INTERRUPTED", "GitHub bağlantısı yarıda kesildi.", true, inner: ex);
        }
    }

    private static ReleaseInfo Parse(JsonElement release)
    {
        try
        {
            var notes = release.TryGetProperty("body", out var body) ? body.GetString() : null;
            return new ReleaseInfo(
                release.GetProperty("id").GetInt64(),
                release.GetProperty("tag_name").GetString() ?? throw Invalid(),
                release.GetProperty("prerelease").GetBoolean(),
                release.GetProperty("draft").GetBoolean(),
                release.TryGetProperty("name", out var name) ? name.GetString() : null,
                notes is { Length: > MaxNotes } ? notes[..MaxNotes] : notes,
                release.TryGetProperty("published_at", out var published) && published.ValueKind == JsonValueKind.String ? published.GetDateTimeOffset() : null,
                [.. release.GetProperty("assets").EnumerateArray().Select(a => new ReleaseAsset(
                    a.GetProperty("name").GetString() ?? throw Invalid(), a.GetProperty("size").GetInt64(), a.GetProperty("state").GetString() == "uploaded",
                    a.GetProperty("browser_download_url").GetString() ?? throw Invalid()))]);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw Invalid(ex);
        }
    }

    private static UpdateSourceException Invalid(Exception? inner = null) => new("UPDATE_SOURCE_INVALID", "GitHub yanıtı okunamadı.", false, inner: inner);
}
