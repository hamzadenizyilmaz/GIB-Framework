using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Renci.SshNet;

namespace GIBFramework.Services.Backup;

public sealed class BackupStorageAdapters(IHttpClientFactory httpFactory, IHostEnvironment env)
{
    public void AssertSecureTransport(BackupProviderKind provider, BackupConfigSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (provider is BackupProviderKind.AmazonS3 or BackupProviderKind.CloudflareR2 or BackupProviderKind.MinIO or BackupProviderKind.BackblazeB2 or BackupProviderKind.Wasabi
            && !string.IsNullOrWhiteSpace(s.EndpointUrl))
        {
            AssertSafeRemoteUri(s.EndpointUrl.Trim(), "Depolama uç nokta adresi geçersiz.");
        }

        if (provider == BackupProviderKind.WebDav)
        {
            WebDavBase(s);
        }

        if (provider == BackupProviderKind.Ftps || (provider == BackupProviderKind.SftpFtps && IsFtps(s)))
        {
            RequireFtpTls(s);
        }
    }

    private static string WebDavBase(BackupConfigSettings s) =>
        AssertSafeRemoteUri(RequireNonEmpty(s.WebDavUrl ?? s.EndpointUrl, "WebDAV URL gereklidir.").Trim(), "WebDAV adresi geçersiz.").AbsoluteUri.TrimEnd('/');

    private static void RequireFtpTls(BackupConfigSettings s)
    {
        if (!s.UseSsl)
            throw new ValidationFailedException("BACKUP_INSECURE_TRANSPORT", "Yedekler şifresiz FTP ile gönderilemez. Profilde TLS kullanımını açın veya SFTP seçin.", []);
    }

    public async Task TestConnectionAsync(BackupProviderKind provider, BackupConfigSettings s, string? secret, CancellationToken ct)
    {
        var probeName = $"_gib-probe-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.txt";
        var probeBytes = "GIBFramework backup probe OK"u8.ToArray();
        var key = await UploadAsync(provider, s, secret, probeName, probeBytes, ct);
        await DeleteAsync(provider, s, secret, key, ct);
    }

    public Task<string> UploadAsync(BackupProviderKind provider, BackupConfigSettings s, string? secret, string fileName, byte[] data, CancellationToken ct)
    {
        var key = CombinePrefix(s.PathPrefix, Path.GetFileName(fileName));
        AssertSafeKey(key);
        return provider switch
        {
            BackupProviderKind.LocalDisk => UploadLocalAsync(ResolveLocalDir(s), fileName, data, ct),
            BackupProviderKind.NasSmb => UploadSmbAsync(s, secret, fileName, data, ct),
            BackupProviderKind.AmazonS3 or BackupProviderKind.CloudflareR2 or BackupProviderKind.MinIO or BackupProviderKind.BackblazeB2 or BackupProviderKind.Wasabi
                => UploadS3Async(provider, s, secret, key, data, ct),
            BackupProviderKind.AzureBlob => UploadAzureAsync(s, secret, key, data, ct),
            BackupProviderKind.GoogleCloudStorage => UploadGcsAsync(s, secret, key, data, ct),
            BackupProviderKind.WebDav => UploadWebDavAsync(s, secret, key, data, ct),
            BackupProviderKind.Sftp => UploadSftpAsync(s, secret, key, data, ct),
            BackupProviderKind.Ftps => UploadFtpsAsync(s, secret, key, data, ct),
            BackupProviderKind.SftpFtps => IsFtps(s) ? UploadFtpsAsync(s, secret, key, data, ct) : UploadSftpAsync(s, secret, key, data, ct),
            _ => throw new NotSupportedException($"Desteklenmeyen yedekleme sağlayıcısı: {provider}"),
        };
    }

    public Task<byte[]> DownloadAsync(BackupProviderKind provider, BackupConfigSettings s, string? secret, string remoteKeyOrFileName, CancellationToken ct)
    {
        return provider switch
        {
            BackupProviderKind.LocalDisk => File.ReadAllBytesAsync(ResolveContainedFile(ResolveLocalDir(s), Path.GetFileName(remoteKeyOrFileName)), ct),
            BackupProviderKind.NasSmb => DownloadSmbAsync(s, secret, Path.GetFileName(remoteKeyOrFileName), ct),
            BackupProviderKind.AmazonS3 or BackupProviderKind.CloudflareR2 or BackupProviderKind.MinIO or BackupProviderKind.BackblazeB2 or BackupProviderKind.Wasabi
                => DownloadS3Async(provider, s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.AzureBlob => DownloadAzureAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.GoogleCloudStorage => DownloadGcsAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.WebDav => DownloadWebDavAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.Sftp => DownloadSftpAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.Ftps => DownloadFtpsAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.SftpFtps => IsFtps(s) ? DownloadFtpsAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct) : DownloadSftpAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            _ => throw new NotSupportedException($"Desteklenmeyen yedekleme sağlayıcısı: {provider}"),
        };
    }

    public Task DeleteAsync(BackupProviderKind provider, BackupConfigSettings s, string? secret, string remoteKeyOrFileName, CancellationToken ct)
    {
        return provider switch
        {
            BackupProviderKind.LocalDisk => DeleteLocal(ResolveLocalDir(s), Path.GetFileName(remoteKeyOrFileName)),
            BackupProviderKind.NasSmb => DeleteSmbAsync(s, secret, Path.GetFileName(remoteKeyOrFileName)),
            BackupProviderKind.AmazonS3 or BackupProviderKind.CloudflareR2 or BackupProviderKind.MinIO or BackupProviderKind.BackblazeB2 or BackupProviderKind.Wasabi
                => DeleteS3Async(provider, s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.AzureBlob => DeleteAzureAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.GoogleCloudStorage => DeleteGcsAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.WebDav => DeleteWebDavAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.Sftp => DeleteSftpAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.Ftps => DeleteFtpsAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            BackupProviderKind.SftpFtps => IsFtps(s) ? DeleteFtpsAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct) : DeleteSftpAsync(s, secret, AssertSafeKey(remoteKeyOrFileName), ct),
            _ => Task.CompletedTask,
        };
    }

    private string ResolveLocalDir(BackupConfigSettings s)
    {
        var defaultRoot = Path.GetFullPath(Path.Combine(env.ContentRootPath, "App_Data", "backups"));
        var dir = string.IsNullOrWhiteSpace(s.DirectoryPath)
            ? defaultRoot
            : Path.IsPathRooted(s.DirectoryPath)
                ? Path.GetFullPath(s.DirectoryPath)
                : ResolveContainedPath(env.ContentRootPath, s.DirectoryPath);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string ResolveContainedPath(string rootDir, string relativePath)
    {
        var fullRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullTarget = Path.GetFullPath(Path.Combine(fullRoot, relativePath.TrimStart('\\', '/')));
        if (!fullTarget.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new ValidationFailedException("BACKUP_PATH_TRAVERSAL", "Geçersiz veya kök klasör dışına çıkan yedek yolu.", []);
        return fullTarget;
    }

    private static string ResolveContainedFile(string rootDir, string fileName) => ResolveContainedPath(rootDir, fileName);

    public static string AssertSafeKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Contains("..", StringComparison.Ordinal) || key.IndexOfAny(['\r', '\n', '\0']) >= 0)
            throw new ValidationFailedException("BACKUP_KEY_INVALID", "Yedek dosya anahtarı güvensiz karakterler içeriyor.", []);
        return key;
    }

    private static async Task<string> UploadLocalAsync(string dir, string fileName, byte[] data, CancellationToken ct)
    {
        var full = Path.Combine(dir, Path.GetFileName(fileName));
        await File.WriteAllBytesAsync(full, data, ct);
        return full;
    }

    private static Task DeleteLocal(string dir, string fileName)
    {
        var full = Path.Combine(dir, Path.GetFileName(fileName));
        if (File.Exists(full)) File.Delete(full);
        return Task.CompletedTask;
    }

    private static async Task<string> UploadSmbAsync(BackupConfigSettings s, string? password, string fileName, byte[] data, CancellationToken ct)
    {
        var share = RequireNonEmpty(s.SharePath, "NAS/SMB paylaşım yolu (ör. \\\\sunucu\\yedekler) gereklidir.");
        return await WithSmbConnection(share, s.Username, password, async dir =>
        {
            var sub = string.IsNullOrWhiteSpace(s.PathPrefix) ? dir : Path.Combine(dir, s.PathPrefix.Trim('\\', '/'));
            Directory.CreateDirectory(sub);
            var target = Path.Combine(sub, Path.GetFileName(fileName));
            await File.WriteAllBytesAsync(target, data, ct);
            return target;
        });
    }

    private static async Task<byte[]> DownloadSmbAsync(BackupConfigSettings s, string? password, string fileName, CancellationToken ct)
    {
        var share = RequireNonEmpty(s.SharePath, "NAS/SMB paylaşım yolu gereklidir.");
        return await WithSmbConnection(share, s.Username, password, async dir =>
        {
            var sub = string.IsNullOrWhiteSpace(s.PathPrefix) ? dir : Path.Combine(dir, s.PathPrefix.Trim('\\', '/'));
            return await File.ReadAllBytesAsync(Path.Combine(sub, fileName), ct);
        });
    }

    private static Task DeleteSmbAsync(BackupConfigSettings s, string? password, string fileName)
    {
        var share = RequireNonEmpty(s.SharePath, "NAS/SMB paylaşım yolu gereklidir.");
        return WithSmbConnection(share, s.Username, password, dir =>
        {
            var sub = string.IsNullOrWhiteSpace(s.PathPrefix) ? dir : Path.Combine(dir, s.PathPrefix.Trim('\\', '/'));
            var target = Path.Combine(sub, fileName);
            if (File.Exists(target)) File.Delete(target);
            return Task.FromResult(true);
        });
    }

    private static async Task<T> WithSmbConnection<T>(string share, string? username, string? password, Func<string, Task<T>> action)
    {
        var connected = false;
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(username) && !string.IsNullOrEmpty(password))
        {
            var nr = new NetResource { dwType = 1, lpRemoteName = share.TrimEnd('\\') };
            var res = WNetAddConnection2(nr, password, username, 0);
            if (res is not (0 or 1219))
                throw new InvalidOperationException($"NAS/SMB bağlantısı kurulamadı (Win32 hata {res}).");
            connected = res == 0;
        }
        try
        {
            return await action(share);
        }
        finally
        {
            if (connected && OperatingSystem.IsWindows())
                _ = WNetCancelConnection2(share.TrimEnd('\\'), 0, true);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class NetResource
    {
        public int dwScope;
        public int dwType;
        public int dwDisplayType;
        public int dwUsage;
        public string? lpLocalName;
        public string? lpRemoteName;
        public string? lpComment;
        public string? lpProvider;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection2(NetResource netResource, string? password, string? username, int flags);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetCancelConnection2(string name, int flags, bool force);

    private async Task<string> UploadS3Async(BackupProviderKind provider, BackupConfigSettings s, string? secret, string key, byte[] data, CancellationToken ct)
    {
        using var req = BuildS3Request(HttpMethod.Put, provider, s, secret, key, data);
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, BackupProviderCatalog.LabelOf(provider), ct);
        return key;
    }

    private async Task<byte[]> DownloadS3Async(BackupProviderKind provider, BackupConfigSettings s, string? secret, string key, CancellationToken ct)
    {
        using var req = BuildS3Request(HttpMethod.Get, provider, s, secret, key, null);
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, BackupProviderCatalog.LabelOf(provider), ct);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task DeleteS3Async(BackupProviderKind provider, BackupConfigSettings s, string? secret, string key, CancellationToken ct)
    {
        using var req = BuildS3Request(HttpMethod.Delete, provider, s, secret, key, null);
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        if ((int)resp.StatusCode != 404)
            await EnsureSuccessAsync(resp, BackupProviderCatalog.LabelOf(provider), ct);
    }

    private static HttpRequestMessage BuildS3Request(HttpMethod method, BackupProviderKind provider, BackupConfigSettings s, string? secretKey, string objectKey, byte[]? body)
    {
        var bucket = RequireNonEmpty(s.BucketName, "Bucket adı gereklidir.");
        var accessKey = RequireNonEmpty(s.AccessKey, "Access Key gereklidir.");
        var secret = RequireNonEmpty(secretKey, "Secret Key gereklidir.");
        var region = string.IsNullOrWhiteSpace(s.Region) ? DefaultRegion(provider) : s.Region.Trim();

        var endpointRaw = string.IsNullOrWhiteSpace(s.EndpointUrl) ? DefaultEndpoint(provider, region) : s.EndpointUrl.Trim();
        var baseUri = AssertSafeRemoteUri(endpointRaw, "Depolama uç nokta adresi geçersiz.");

        var cleanKey = objectKey.TrimStart('/');
        var encodedKey = string.Join('/', cleanKey.Split('/').Select(Uri.EscapeDataString));
        var usePathStyle = s.ForcePathStyle || provider is BackupProviderKind.MinIO or BackupProviderKind.CloudflareR2;
        var uri = usePathStyle
            ? new Uri($"{baseUri.Scheme}://{baseUri.Authority}/{Uri.EscapeDataString(bucket)}/{encodedKey}")
            : new Uri($"{baseUri.Scheme}://{bucket}.{baseUri.Authority}/{encodedKey}");

        var now = DateTimeOffset.UtcNow;
        var amzDate = now.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);
        var dateStamp = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var payloadHash = Sha256Hex(body ?? []);

        var req = new HttpRequestMessage(method, uri);
        if (body is not null)
            req.Content = new ByteArrayContent(body);
        req.Headers.Host = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
        req.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);

        var canonicalHeaders = $"host:{req.Headers.Host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonicalRequest = $"{method.Method}\n{uri.AbsolutePath}\n\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var scope = $"{dateStamp}/{region}/s3/aws4_request";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Sha256Hex(Encoding.UTF8.GetBytes(canonicalRequest))}";

        var kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secret), dateStamp);
        var kRegion = HmacSha256(kDate, region);
        var kService = HmacSha256(kRegion, "s3");
        var kSigning = HmacSha256(kService, "aws4_request");
        var signature = Convert.ToHexStringLower(HmacSha256(kSigning, stringToSign));

        req.Headers.TryAddWithoutValidation("Authorization", $"AWS4-HMAC-SHA256 Credential={accessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}");
        return req;
    }

    private static string DefaultRegion(BackupProviderKind p) => p switch
    {
        BackupProviderKind.CloudflareR2 => "auto",
        BackupProviderKind.Wasabi => "eu-central-1",
        _ => "us-east-1",
    };

    private static string DefaultEndpoint(BackupProviderKind p, string region) => p switch
    {
        BackupProviderKind.AmazonS3 => $"https://s3.{region}.amazonaws.com",
        BackupProviderKind.Wasabi => $"https://s3.{region}.wasabisys.com",
        _ => throw new ValidationFailedException("BACKUP_ENDPOINT", $"{BackupProviderCatalog.LabelOf(p)} için Endpoint URL zorunludur.", []),
    };

    private async Task<string> UploadAzureAsync(BackupConfigSettings s, string? secret, string key, byte[] data, CancellationToken ct)
    {
        using var req = BuildAzureRequest(HttpMethod.Put, s, secret, key, data);
        req.Headers.TryAddWithoutValidation("x-ms-blob-type", "BlockBlob");
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, "Azure Blob Storage", ct);
        return key;
    }

    private async Task<byte[]> DownloadAzureAsync(BackupConfigSettings s, string? secret, string key, CancellationToken ct)
    {
        using var req = BuildAzureRequest(HttpMethod.Get, s, secret, key, null);
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, "Azure Blob Storage", ct);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task DeleteAzureAsync(BackupConfigSettings s, string? secret, string key, CancellationToken ct)
    {
        using var req = BuildAzureRequest(HttpMethod.Delete, s, secret, key, null);
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        if ((int)resp.StatusCode != 404)
            await EnsureSuccessAsync(resp, "Azure Blob Storage", ct);
    }

    private static HttpRequestMessage BuildAzureRequest(HttpMethod method, BackupConfigSettings s, string? secret, string key, byte[]? body)
    {
        var container = RequireNonEmpty(s.BucketName, "Azure Container adı gereklidir.");
        var cleanKey = key.TrimStart('/');
        var encodedKey = string.Join('/', cleanKey.Split('/').Select(Uri.EscapeDataString));

        if (!string.IsNullOrWhiteSpace(secret) && secret.Trim().TrimStart('?').StartsWith("sv=", StringComparison.OrdinalIgnoreCase))
        {
            var account = RequireNonEmpty(s.AccountName, "Azure Storage Account adı gereklidir.");
            var uri = $"https://{account}.blob.core.windows.net/{container}/{encodedKey}?{secret.Trim().TrimStart('?')}";
            var req = new HttpRequestMessage(method, uri);
            if (body is not null) req.Content = new ByteArrayContent(body);
            req.Headers.TryAddWithoutValidation("x-ms-version", "2023-11-03");
            return req;
        }

        var acct = RequireNonEmpty(s.AccountName, "Azure Storage Account adı gereklidir.");
        var sharedKey = RequireNonEmpty(secret, "Azure Account Key veya SAS Token gereklidir.");
        var blobUri = new Uri($"https://{acct}.blob.core.windows.net/{container}/{encodedKey}");
        var reqMsg = new HttpRequestMessage(method, blobUri);
        var rfcDate = DateTimeOffset.UtcNow.ToString("R", CultureInfo.InvariantCulture);
        reqMsg.Headers.TryAddWithoutValidation("x-ms-date", rfcDate);
        reqMsg.Headers.TryAddWithoutValidation("x-ms-version", "2023-11-03");
        var len = body is null ? string.Empty : body.Length.ToString(CultureInfo.InvariantCulture);
        if (body is not null)
        {
            reqMsg.Content = new ByteArrayContent(body);
            reqMsg.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            reqMsg.Headers.TryAddWithoutValidation("x-ms-blob-type", "BlockBlob");
        }

        var msHeaders = method == HttpMethod.Put
            ? $"x-ms-blob-type:BlockBlob\nx-ms-date:{rfcDate}\nx-ms-version:2023-11-03\n"
            : $"x-ms-date:{rfcDate}\nx-ms-version:2023-11-03\n";
        var ctHeader = body is null ? string.Empty : "application/octet-stream";
        var sts = $"{method.Method}\n\n\n{len}\n\n{ctHeader}\n\n\n\n\n\n\n{msHeaders}/{acct}/{container}/{encodedKey}";
        using var hmac = new HMACSHA256(Convert.FromBase64String(sharedKey.Trim()));
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(sts)));
        reqMsg.Headers.TryAddWithoutValidation("Authorization", $"SharedKey {acct}:{sig}");
        return reqMsg;
    }

    private async Task<string> UploadGcsAsync(BackupConfigSettings s, string? secret, string key, byte[] data, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(s.AccessKey))
            return await UploadS3Async(BackupProviderKind.GoogleCloudStorage, s with { EndpointUrl = "https://storage.googleapis.com", Region = "auto", ForcePathStyle = true }, secret, key, data, ct);

        var token = await GetGcsOAuthTokenAsync(RequireNonEmpty(secret, "Google Service Account JSON veya HMAC Secret gereklidir."), ct);
        var bucket = Uri.EscapeDataString(RequireNonEmpty(s.BucketName, "GCS Bucket adı gereklidir."));
        var url = $"https://storage.googleapis.com/upload/storage/v1/b/{bucket}/o?uploadType=media&name={Uri.EscapeDataString(key.TrimStart('/'))}";
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(data) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, "Google Cloud Storage", ct);
        return key;
    }

    private async Task<byte[]> DownloadGcsAsync(BackupConfigSettings s, string? secret, string key, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(s.AccessKey))
            return await DownloadS3Async(BackupProviderKind.GoogleCloudStorage, s with { EndpointUrl = "https://storage.googleapis.com", Region = "auto", ForcePathStyle = true }, secret, key, ct);

        var token = await GetGcsOAuthTokenAsync(RequireNonEmpty(secret, "Service Account JSON gereklidir."), ct);
        var bucket = Uri.EscapeDataString(RequireNonEmpty(s.BucketName, "GCS Bucket adı gereklidir."));
        var url = $"https://storage.googleapis.com/storage/v1/b/{bucket}/o/{Uri.EscapeDataString(key.TrimStart('/'))}?alt=media";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, "Google Cloud Storage", ct);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task DeleteGcsAsync(BackupConfigSettings s, string? secret, string key, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(s.AccessKey))
        {
            await DeleteS3Async(BackupProviderKind.GoogleCloudStorage, s with { EndpointUrl = "https://storage.googleapis.com", Region = "auto", ForcePathStyle = true }, secret, key, ct);
            return;
        }
        var token = await GetGcsOAuthTokenAsync(RequireNonEmpty(secret, "Service Account JSON gereklidir."), ct);
        var bucket = Uri.EscapeDataString(RequireNonEmpty(s.BucketName, "GCS Bucket adı gereklidir."));
        var url = $"https://storage.googleapis.com/storage/v1/b/{bucket}/o/{Uri.EscapeDataString(key.TrimStart('/'))}";
        using var req = new HttpRequestMessage(HttpMethod.Delete, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        if ((int)resp.StatusCode != 404) await EnsureSuccessAsync(resp, "Google Cloud Storage", ct);
    }

    private async Task<string> GetGcsOAuthTokenAsync(string serviceAccountJson, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(serviceAccountJson);
        var clientEmail = doc.RootElement.GetProperty("client_email").GetString()!;
        var privateKeyPem = doc.RootElement.GetProperty("private_key").GetString()!;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var header = Base64Url(Encoding.UTF8.GetBytes("""{"alg":"RS256","typ":"JWT"}"""));
        var claim = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = clientEmail,
            scope = "https://www.googleapis.com/auth/devstorage.read_write",
            aud = "https://oauth2.googleapis.com/token",
            exp = now + 3600,
            iat = now,
        }));
        var unsigned = $"{header}.{claim}";
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var sig = Base64Url(rsa.SignData(Encoding.UTF8.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var jwt = $"{unsigned}.{sig}";

        using var client = CreateHttp();
        using var resp = await client.PostAsync("https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = jwt,
            }), ct);
        await EnsureSuccessAsync(resp, "Google OAuth2", ct);
        using var tokDoc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return tokDoc.RootElement.GetProperty("access_token").GetString()!;
    }

    private async Task<string> UploadWebDavAsync(BackupConfigSettings s, string? password, string key, byte[] data, CancellationToken ct)
    {
        var baseUrl = WebDavBase(s);
        var parts = key.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        using var client = CreateHttp();
        if (parts.Length > 1)
        {
            var cur = baseUrl;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                cur = $"{cur}/{Uri.EscapeDataString(parts[i])}";
                using var mkcol = new HttpRequestMessage(new HttpMethod("MKCOL"), cur);
                AttachBasic(mkcol, s.Username, password);
                using var mkResp = await client.SendAsync(mkcol, ct);

            }
        }
        var url = $"{baseUrl}/{string.Join('/', parts.Select(Uri.EscapeDataString))}";
        using var req = new HttpRequestMessage(HttpMethod.Put, url) { Content = new ByteArrayContent(data) };
        AttachBasic(req, s.Username, password);
        using var resp = await client.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, "WebDAV", ct);
        return key;
    }

    private async Task<byte[]> DownloadWebDavAsync(BackupConfigSettings s, string? password, string key, CancellationToken ct)
    {
        var baseUrl = WebDavBase(s);
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/{key.TrimStart('/')}");
        AttachBasic(req, s.Username, password);
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, "WebDAV", ct);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task DeleteWebDavAsync(BackupConfigSettings s, string? password, string key, CancellationToken ct)
    {
        var baseUrl = WebDavBase(s);
        using var req = new HttpRequestMessage(HttpMethod.Delete, $"{baseUrl}/{key.TrimStart('/')}");
        AttachBasic(req, s.Username, password);
        using var client = CreateHttp();
        using var resp = await client.SendAsync(req, ct);
        if ((int)resp.StatusCode != 404) await EnsureSuccessAsync(resp, "WebDAV", ct);
    }

    private static SftpClient CreateSftpClient(BackupConfigSettings s, string? passwordOrKey)
    {
        var host = RequireNonEmpty(s.Host, "SFTP sunucu adresi gereklidir.");
        var user = RequireNonEmpty(s.Username, "SFTP kullanıcı adı gereklidir.");
        var sec = RequireNonEmpty(passwordOrKey, "SFTP şifresi veya private key gereklidir.");
        var port = s.Port ?? 22;

        SftpClient client;
        if (sec.Contains("-----BEGIN", StringComparison.Ordinal))
        {
            using var keyStream = new MemoryStream(Encoding.UTF8.GetBytes(sec));
            client = new SftpClient(host, port, user, new PrivateKeyFile(keyStream));
        }
        else
        {
            client = new SftpClient(host, port, user, sec);
        }

        client.OperationTimeout = TimeSpan.FromMinutes(5);
        try
        {
            ConnectVerified(client, s.HostKeyFingerprint);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static void ConnectVerified(SftpClient client, string? expected)
    {
        static string Normalize(string? value)
        {
            var text = (value ?? string.Empty).Trim();
            return (text.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase) ? text[7..] : text).TrimEnd('=');
        }

        string? presented = null;
        client.HostKeyReceived += (_, e) =>
        {
            presented = Normalize(e.FingerPrintSHA256);
            e.CanTrust = string.Equals(presented, Normalize(expected), StringComparison.Ordinal);
        };
        try
        {
            client.Connect();
        }
        catch (Renci.SshNet.Common.SshConnectionException) when (presented is not null && presented != Normalize(expected))
        {
            throw new ValidationFailedException("BACKUP_CONFIG_INVALID", string.IsNullOrWhiteSpace(expected)
                ? $"SFTP sunucusunun anahtarı henüz onaylanmadı. Sunucu yöneticisinden doğruladıktan sonra parmak izi alanına şunu yazın: SHA256:{presented}"
                : $"SFTP sunucusunun anahtarı kayıtlı parmak iziyle eşleşmiyor (gelen: SHA256:{presented}). Bağlantı kesildi; sunucu yöneticisiyle doğrulayın.", []);
        }
    }

    private static Task<string> UploadSftpAsync(BackupConfigSettings s, string? password, string key, byte[] data, CancellationToken ct) =>
        Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var sftp = CreateSftpClient(s, password);
            var remotePath = "/" + key.TrimStart('/');
            EnsureSftpDir(sftp, Path.GetDirectoryName(remotePath)?.Replace('\\', '/'));
            using var ms = new MemoryStream(data);
            sftp.UploadFile(ms, remotePath, canOverride: true);
            sftp.Disconnect();
            return remotePath;
        }, ct);

    private static Task<byte[]> DownloadSftpAsync(BackupConfigSettings s, string? password, string key, CancellationToken ct) =>
        Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var sftp = CreateSftpClient(s, password);
            using var ms = new MemoryStream();
            sftp.DownloadFile("/" + key.TrimStart('/'), ms);
            sftp.Disconnect();
            return ms.ToArray();
        }, ct);

    private static Task DeleteSftpAsync(BackupConfigSettings s, string? password, string key, CancellationToken ct) =>
        Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var sftp = CreateSftpClient(s, password);
            var remote = "/" + key.TrimStart('/');
            if (sftp.Exists(remote)) sftp.DeleteFile(remote);
            sftp.Disconnect();
        }, ct);

    private static void EnsureSftpDir(SftpClient client, string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || dir == "/") return;
        var current = string.Empty;
        foreach (var part in dir.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current += "/" + part;
            if (!client.Exists(current)) client.CreateDirectory(current);
        }
    }

    private static bool IsFtps(BackupConfigSettings s) =>
        string.Equals(s.Protocol, "FTPS", StringComparison.OrdinalIgnoreCase) || s.Port is 21 or 990;

    private static async Task<string> UploadFtpsAsync(BackupConfigSettings s, string? password, string key, byte[] data, CancellationToken ct)
    {
        RequireFtpTls(s);
        var host = RequireNonEmpty(s.Host, "FTPS sunucu adresi gereklidir.");
        var port = s.Port ?? 21;
        await WithFtpsSession(host, port, RequireNonEmpty(s.Username, "Kullanıcı adı"), RequireNonEmpty(password, "Şifre"), s.UseSsl, async (ctrl, reader, writer) =>
        {
            var dataHostPort = await EnterPassiveAsync(reader, writer, host);
            using var dataTcp = new TcpClient();
            await dataTcp.ConnectAsync(dataHostPort.Host, dataHostPort.Port, ct);
            await SendCmdAsync(writer, $"STOR /{key.TrimStart('/')}");
            await ExpectCodeAsync(reader, 150, 125);
            Stream dataStream = dataTcp.GetStream();
            if (s.UseSsl)
            {
                var sslData = new SslStream(dataStream, leaveInnerStreamOpen: false);
                await sslData.AuthenticateAsClientAsync(host);
                dataStream = sslData;
            }
            await using (dataStream)
            {
                await dataStream.WriteAsync(data, ct);
                await dataStream.FlushAsync(ct);
            }
            await ExpectCodeAsync(reader, 226, 250);
            return key;
        }, ct);
        return key;
    }

    private static async Task<byte[]> DownloadFtpsAsync(BackupConfigSettings s, string? password, string key, CancellationToken ct)
    {
        RequireFtpTls(s);
        var host = RequireNonEmpty(s.Host, "FTPS sunucu adresi gereklidir.");
        var port = s.Port ?? 21;
        return await WithFtpsSession(host, port, RequireNonEmpty(s.Username, "Kullanıcı adı"), RequireNonEmpty(password, "Şifre"), s.UseSsl, async (_, reader, writer) =>
        {
            var dataHostPort = await EnterPassiveAsync(reader, writer, host);
            using var dataTcp = new TcpClient();
            await dataTcp.ConnectAsync(dataHostPort.Host, dataHostPort.Port, ct);
            await SendCmdAsync(writer, $"RETR /{key.TrimStart('/')}");
            await ExpectCodeAsync(reader, 150, 125);
            Stream dataStream = dataTcp.GetStream();
            if (s.UseSsl)
            {
                var sslData = new SslStream(dataStream, leaveInnerStreamOpen: false);
                await sslData.AuthenticateAsClientAsync(host);
                dataStream = sslData;
            }
            using var ms = new MemoryStream();
            await using (dataStream) await dataStream.CopyToAsync(ms, ct);
            await ExpectCodeAsync(reader, 226, 250);
            return ms.ToArray();
        }, ct);
    }

    private static async Task DeleteFtpsAsync(BackupConfigSettings s, string? password, string key, CancellationToken ct)
    {
        RequireFtpTls(s);
        var host = RequireNonEmpty(s.Host, "FTPS sunucu adresi gereklidir.");
        var port = s.Port ?? 21;
        await WithFtpsSession<bool>(host, port, RequireNonEmpty(s.Username, "Kullanıcı adı"), RequireNonEmpty(password, "Şifre"), s.UseSsl, async (ctrl, reader, writer) =>
        {
            await SendCmdAsync(writer, $"DELE /{key.TrimStart('/')}");
            await reader.ReadLineAsync(ct);
            return true;
        }, ct);
    }

    private static async Task<T> WithFtpsSession<T>(string host, int port, string user, string pass, bool useSsl,
        Func<Stream, StreamReader, StreamWriter, Task<T>> work, CancellationToken ct)
    {
        using var tcp = new TcpClient();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(10));
        using var abort = limit.Token.Register(tcp.Dispose);
        await tcp.ConnectAsync(host, port, limit.Token);
        Stream stream = tcp.GetStream();
        var reader = new StreamReader(stream, Encoding.ASCII);
        var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        await ExpectCodeAsync(reader, 220);
        if (useSsl)
        {
            await SendCmdAsync(writer, "AUTH TLS");
            await ExpectCodeAsync(reader, 234);
            var ssl = new SslStream(stream, leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsClientAsync(host);
            stream = ssl;
            reader = new StreamReader(stream, Encoding.ASCII);
            writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            await SendCmdAsync(writer, "PBSZ 0");
            await ExpectCodeAsync(reader, 200);
            await SendCmdAsync(writer, "PROT P");
            await ExpectCodeAsync(reader, 200);
        }
        await SendCmdAsync(writer, $"USER {user}");
        var code = await ReadCodeAsync(reader);
        if (code == 331)
        {
            await SendCmdAsync(writer, $"PASS {pass}");
            await ExpectCodeAsync(reader, 230);
        }
        else if (code != 230) throw new InvalidOperationException($"FTPS kimlik doğrulama hatası ({code}).");
        await SendCmdAsync(writer, "TYPE I");
        await ExpectCodeAsync(reader, 200);
        var result = await work(stream, reader, writer);
        await SendCmdAsync(writer, "QUIT");
        return result;
    }

    private static async Task<(string Host, int Port)> EnterPassiveAsync(StreamReader reader, StreamWriter writer, string fallbackHost)
    {
        await SendCmdAsync(writer, "PASV");
        var line = await ExpectLineAsync(reader, 227);
        var start = line.IndexOf('(');
        var end = line.IndexOf(')');
        if (start < 0 || end <= start) throw new InvalidOperationException("FTPS PASV yanıtı anlaşılamadı.");
        var nums = line[(start + 1)..end].Split(',').Select(int.Parse).ToArray();
        return (nums.Length >= 6 ? fallbackHost : fallbackHost, (nums[4] << 8) + nums[5]);
    }

    private static Task SendCmdAsync(StreamWriter writer, string cmd)
    {
        if (cmd.IndexOfAny(['\r', '\n', '\0']) >= 0)
            throw new ValidationFailedException("BACKUP_CRLF_REJECTED", "FTP komutunda geçersiz kontrol karakteri.", []);
        return writer.WriteLineAsync(cmd);
    }

    private static Uri AssertSafeRemoteUri(string rawUrl, string errorMessage)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            throw new ValidationFailedException("BACKUP_ENDPOINT", errorMessage, []);
        if (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback)
            throw new ValidationFailedException("BACKUP_INSECURE_TRANSPORT", "Yedekler şifresiz HTTP ile gönderilemez. https:// ile başlayan bir adres girin.", []);
        var host = uri.Host;
        if (host.Equals("169.254.169.254", StringComparison.OrdinalIgnoreCase)
            || host.Equals("metadata.google.internal", StringComparison.OrdinalIgnoreCase))
            throw new ValidationFailedException("BACKUP_SSRF_BLOCKED", "Bulut metadata adresine yedekleme hedefi tanımlanamaz.", []);
        return uri;
    }

    private static async Task<int> ReadCodeAsync(StreamReader reader)
    {
        var line = await reader.ReadLineAsync() ?? throw new InvalidOperationException("FTPS sunucu bağlantısı kapandı.");
        return line.Length >= 3 && int.TryParse(line[..3], out var code) ? code : 0;
    }

    private static async Task<string> ExpectLineAsync(StreamReader reader, params int[] expected)
    {
        var line = await reader.ReadLineAsync() ?? throw new InvalidOperationException("FTPS yanıt alınamadı.");
        while (line.Length >= 4 && line[3] == '-') line = await reader.ReadLineAsync() ?? line;
        var code = line.Length >= 3 && int.TryParse(line[..3], out var c) ? c : 0;
        if (!expected.Contains(code)) throw new InvalidOperationException($"FTPS hatası: {line}");
        return line;
    }

    private static async Task ExpectCodeAsync(StreamReader reader, params int[] expected) => _ = await ExpectLineAsync(reader, expected);

    private HttpClient CreateHttp() => httpFactory.CreateClient("BackupStorage");

    private static void AttachBasic(HttpRequestMessage req, string? user, string? pass)
    {
        if (!string.IsNullOrWhiteSpace(user))
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{pass ?? string.Empty}")));
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage resp, string label, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;
        var text = await resp.Content.ReadAsStringAsync(ct);
        throw new ProviderUnavailableException($"{label} depolama hatası (HTTP {(int)resp.StatusCode}): {(text.Length > 240 ? text[..240] : text)}");
    }

    private static string CombinePrefix(string? prefix, string fileName) =>
        string.IsNullOrWhiteSpace(prefix) ? fileName : $"{prefix.Trim().Trim('/')}/{fileName}";

    private static string RequireNonEmpty(string? value, string message) =>
        string.IsNullOrWhiteSpace(value) ? throw new ValidationFailedException("BACKUP_CONFIG_INVALID", message, []) : value.Trim();

    private static string Sha256Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static byte[] HmacSha256(byte[] key, string text)
    {
        using var h = new HMACSHA256(key);
        return h.ComputeHash(Encoding.UTF8.GetBytes(text));
    }

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
