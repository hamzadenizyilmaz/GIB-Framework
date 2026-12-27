using System.Formats.Asn1;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace GIBFramework.Services.Signing;

public enum TimestampAuth
{
    None,

    /// <summary>HTTP Basic; parola açık gitmesin diye yalnız HTTPS adresinde.</summary>
    Basic,

    /// <summary>
    /// Kamu SM "identity" başlığı. Biçimi Kamu SM belgelerinde yayımlanmamıştır; açık kaynak istemcilerdeki davranışa göre
    /// yazılmıştır ve gerçek hesapla denenmemiştir.
    /// </summary>
    KamuSm,
}

/// <summary>Zaman damgası ayarının dışarı verilen biçimi; parola hiçbir zaman dönmez.</summary>
public sealed record TimestampSettingsView(string Url, TimestampAuth Auth, string? UserName, bool HasPassword, bool Configured);

public sealed record SaveTimestampSettingsRequest(string? Url, TimestampAuth Auth, string? UserName, string? Password, bool ClearPassword = false);

/// <summary>Zaman damgası hizmetinin sunucu geneli ayarı. Parola, DataProtection ile şifrelenmiş olarak App_Data altında durur.</summary>
public sealed class TimestampSettingsStore(IHostEnvironment host, IDataProtectionProvider protection)
{
    private sealed record Stored(string Url, TimestampAuth Auth, string? UserName, string? PasswordProtected);

    private readonly string _path = Path.Combine(host.ContentRootPath, "App_Data", "timestamp.json");
    private readonly IDataProtector _protector = protection.CreateProtector("GIBFramework.Timestamp.Secret.v1");
    private readonly Lock _gate = new();

    public TimestampSettingsView View()
    {
        var s = Load();
        return new TimestampSettingsView(s?.Url ?? string.Empty, s?.Auth ?? TimestampAuth.None, s?.UserName, s?.PasswordProtected is not null, s is not null);
    }

    public TimestampSettingsView Save(SaveTimestampSettingsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(request.Url))
            {
                File.Delete(_path);
                return View();
            }

            var problems = new List<string>();
            if (request.Url.Trim().Length > 500 || !Uri.TryCreate(request.Url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
                || uri.UserInfo.Length > 0 || (uri.IsLoopback && !host.IsDevelopment()))
            {
                throw new ValidationFailedException("SYSTEM_SETTINGS_INVALID", "Zaman damgası adresi geçerli bir HTTP veya HTTPS adresi olmalıdır.", []);
            }

            var existing = Load();
            // Adres veya kullanıcı değişince eski parola yeni hedefe taşınmaz.
            var sameTarget = existing is not null && existing.Auth == request.Auth && existing.UserName == request.UserName?.Trim()
                && Uri.TryCreate(existing.Url, UriKind.Absolute, out var old) && old.GetLeftPart(UriPartial.Authority) == uri.GetLeftPart(UriPartial.Authority);
            var password = request.Auth == TimestampAuth.None || request.ClearPassword ? null
                : !string.IsNullOrEmpty(request.Password) ? _protector.Protect(request.Password)
                : sameTarget ? existing!.PasswordProtected : null;
            if (request.Password is { Length: > 0 } entered && entered.All(c => c is '*' or '•' or '●')) problems.Add("Maskeli yer tutucu parola olarak kaydedilemez.");
            if (request.Auth != TimestampAuth.None && (string.IsNullOrWhiteSpace(request.UserName) || password is null)) problems.Add("Kullanıcı ve parola zorunludur; adres veya kullanıcı değiştiyse parolayı yeniden girin.");
            if (request.Auth == TimestampAuth.Basic && uri.Scheme != Uri.UriSchemeHttps) problems.Add("Parolalı bağlantı yalnız HTTPS adresinde kullanılabilir.");
            if (request.Auth == TimestampAuth.KamuSm && !int.TryParse(request.UserName, out _)) problems.Add("Kamu SM kullanıcı numarası yalnız rakamlardan oluşur.");
            if (problems.Count > 0) throw new ValidationFailedException("SYSTEM_SETTINGS_INVALID", "Zaman damgası ayarları kaydedilmedi.", problems);

            AtomicFile.WriteJson(_path, new Stored(uri.AbsoluteUri, request.Auth, request.Auth == TimestampAuth.None ? null : request.UserName!.Trim(), password), JsonDefaults.Indented);
            return View();
        }
    }

    internal (string Url, TimestampAuth Auth, string? UserName, string? Password)? Resolve()
    {
        if (Load() is not { } s) return null;
        try
        {
            return (s.Url, s.Auth, s.UserName, s.PasswordProtected is null ? null : _protector.Unprotect(s.PasswordProtected));
        }
        catch (CryptographicException)
        {
            throw new ValidationFailedException("EARSIV_TIMESTAMP_REQUIRED", "Kayıtlı zaman damgası parolası bu sunucuda çözülemedi. Sistem ayarlarından yeniden girin.", []);
        }
    }

    private Stored? Load()
    {
        if (!File.Exists(_path)) return null;
        try
        {
            return JsonDefaults.Deserialize<Stored>(File.ReadAllText(_path));
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new ValidationFailedException("EARSIV_TIMESTAMP_REQUIRED", "Zaman damgası ayar dosyası okunamadı. Sistem ayarlarından yeniden kaydedin.", []);
        }
    }
}

public interface ITimestampService
{
    /// <summary>SHA-256 özetini damgalatır; yanıt özet, nonce ve imza bakımından doğrulanmadan dönmez.</summary>
    Task<Rfc3161TimestampToken> StampAsync(byte[] sha256, CancellationToken ct);
}

/// <summary>RFC 3161 zaman damgası istemcisi.</summary>
public sealed class TimestampService(IHttpClientFactory http, TimestampSettingsStore settings) : ITimestampService
{
    public const string HttpClientName = "SignaturePki";

    public async Task<Rfc3161TimestampToken> StampAsync(byte[] sha256, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sha256);
        var target = settings.Resolve()
            ?? throw new ValidationFailedException("EARSIV_TIMESTAMP_REQUIRED",
                "e-Arşiv raporu zaman damgası ister, ancak zaman damgası hizmeti tanımlı değil. Sistem ayarlarından adres ve hesap bilgilerini girin.", []);

        var request = Rfc3161TimestampRequest.CreateFromHash(sha256, HashAlgorithmName.SHA256, nonce: RandomNumberGenerator.GetBytes(8), requestSignerCertificates: true);
        using var message = new HttpRequestMessage(HttpMethod.Post, target.Url) { Content = new ByteArrayContent(request.Encode()) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/timestamp-query");
        if (target.Auth == TimestampAuth.Basic)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{target.UserName}:{target.Password}")));
        }
        else if (target.Auth == TimestampAuth.KamuSm)
        {
            message.Headers.TryAddWithoutValidation("identity", KamuSmIdentity(int.Parse(target.UserName!, System.Globalization.CultureInfo.InvariantCulture), target.Password!, sha256));
        }

        byte[] body;
        try
        {
            using var client = http.CreateClient(HttpClientName);
            using var response = await client.SendAsync(message, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new ProviderUnavailableException($"Zaman damgası hizmeti HTTP {(int)response.StatusCode} döndürdü.");
            }
            body = await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ProviderUnavailableException("Zaman damgası hizmetine ulaşılamadı veya yanıt süresi aşıldı.");
        }

        try
        {
            var token = request.ProcessResponse(body, out _);
            if (!token.VerifySignatureForHash(sha256, HashAlgorithmName.SHA256, out _, token.AsSignedCms().Certificates))
            {
                throw new CryptographicException("imza doğrulanamadı");
            }
            return token;
        }
        catch (CryptographicException ex)
        {
            throw new DomainException("EARSIV_TIMESTAMP_FAILED", $"Zaman damgası hizmetinin yanıtı kabul edilmedi: {ex.Message}");
        }
    }

    /// <summary>hex(SEQUENCE { kullanıcı no, tuz, yineleme, IV, AES-256-CBC(PBKDF2-SHA256(parola), özet) })</summary>
    internal static string KamuSmIdentity(int userId, string password, byte[] hash)
    {
        const int iterations = 100;
        var salt = RandomNumberGenerator.GetBytes(8);
        var iv = RandomNumberGenerator.GetBytes(16);
        using var aes = Aes.Create();
        aes.Key = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
        var cipher = aes.EncryptCbc(hash, iv, PaddingMode.PKCS7);

        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(userId);
            writer.WriteOctetString(salt);
            writer.WriteInteger(iterations);
            writer.WriteOctetString(iv);
            writer.WriteOctetString(cipher);
        }
        return Convert.ToHexStringLower(writer.Encode());
    }
}
