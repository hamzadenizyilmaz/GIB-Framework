using System.Security.Cryptography;
using System.Text.Json;

namespace GIBFramework.Services.Updates;

public sealed record TrustedUpdateKey(string KeyId, string PublicKeyPem);

public sealed class UpdateTrust
{
    private const int MinimumKeyBits = 3072;
    private readonly Dictionary<string, byte[]> _keys = new(StringComparer.Ordinal);

    public UpdateTrust(IEnumerable<TrustedUpdateKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        foreach (var key in keys)
        {
            if (string.IsNullOrWhiteSpace(key.KeyId) || key.PublicKeyPem is null || key.PublicKeyPem.Contains("PRIVATE KEY", StringComparison.Ordinal))
                throw new UpdateException("UPDATE_TRUST_INVALID", "Güvenilen yayın anahtarı tanımı geçersiz. Yalnız kimliği olan açık anahtar tanımlanabilir.");
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportFromPem(key.PublicKeyPem);
                if (rsa.KeySize < MinimumKeyBits) throw new CryptographicException("kısa anahtar");
                if (!_keys.TryAdd(key.KeyId, rsa.ExportSubjectPublicKeyInfo()))
                    throw new UpdateException("UPDATE_TRUST_INVALID", $"Yayın anahtarı kimliği yinelenmiş: {key.KeyId}.");
            }
            catch (Exception ex) when (ex is CryptographicException or ArgumentException)
            {
                throw new UpdateException("UPDATE_TRUST_INVALID", $"Yayın anahtarı okunamadı veya {MinimumKeyBits} bitten kısa: {key.KeyId}.", ex);
            }
        }
    }

    public bool HasKeys => _keys.Count > 0;

    public static UpdateTrust Load(IEnumerable<TrustedUpdateKey>? configured = null)
    {
        using var stream = typeof(UpdateTrust).Assembly.GetManifestResourceStream("Gib.Updates.TrustedKeys")!;
        var embedded = JsonSerializer.Deserialize<TrustedUpdateKey[]>(stream, JsonSerializerOptions.Web) ?? [];
        return new UpdateTrust([.. embedded, .. configured ?? []]);
    }

    public void Verify(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> signature, string keyId)
    {
        if (!HasKeys) throw new UpdateException("UPDATE_TRUST_MISSING", "Güvenilen yayın anahtarı tanımlı değil. Paket indirilemez ve kurulamaz.");
        if (!_keys.TryGetValue(keyId, out var key)) throw new UpdateException("UPDATE_KEY_UNKNOWN", "Paket güvenilmeyen bir anahtarla imzalanmış.");
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(key, out _);
        if (!rsa.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new UpdateException("UPDATE_SIGNATURE_INVALID", "Paket tanımının imzası doğrulanamadı.");
    }
}
