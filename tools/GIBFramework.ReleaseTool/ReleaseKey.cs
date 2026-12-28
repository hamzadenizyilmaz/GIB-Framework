using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using GIBFramework.Services.Updates;

namespace GIBFramework.ReleaseTool;

public static class ReleaseKey
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Create(string keyId, string privateKeyFile, string trustedKeysFile)
    {
        var target = Path.GetFullPath(privateKeyFile);
        for (var directory = Path.GetDirectoryName(target); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (File.Exists(Path.Combine(directory, "GIBFramework.sln")) || Directory.Exists(Path.Combine(directory, ".git")))
                throw new ArgumentException("Özel anahtar depo klasörünün dışında saklanmalıdır.");
        }

        var trusted = JsonSerializer.Deserialize<List<TrustedUpdateKey>>(File.ReadAllBytes(trustedKeysFile), Json) ?? [];
        using var key = RSA.Create(3072);
        trusted.Add(new TrustedUpdateKey(keyId, key.ExportSubjectPublicKeyInfoPem()));
        _ = new UpdateTrust(trusted);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using (var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            writer.WriteLine(key.ExportPkcs8PrivateKeyPem());
        }

        File.WriteAllText(trustedKeysFile, JsonSerializer.Serialize(trusted, Json) + Environment.NewLine);
    }
}
