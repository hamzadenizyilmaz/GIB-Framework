using System.IO.Compression;
using System.Security.Cryptography;
using GIBFramework.Services.Updates;

namespace GIBFramework.ReleaseTool;

public static class ReleasePackage
{
    public static string Pack(string publishDirectory, string outputDirectory, string version)
    {
        if (InstalledVersion.Read(publishDirectory)?.Core != version || InstalledVersion.ReadPanel(publishDirectory) != version)
            throw new UpdateException("UPDATE_PACKAGE_VERSION", "Yayın çıktısındaki sunucu veya panel sürümü istenen sürümle uyuşmuyor.");
        Directory.CreateDirectory(outputDirectory);
        var path = Path.Combine(outputDirectory, UpdateManifest.AssetNameFor(version));
        using var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var file in Directory.EnumerateFiles(publishDirectory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(publishDirectory, f).Replace('\\', '/')).Order(StringComparer.Ordinal))
        {
            var entry = zip.CreateEntry(file, CompressionLevel.Optimal);
            entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var target = entry.Open();
            using var source = File.OpenRead(Path.Combine(publishDirectory, file));
            source.CopyTo(target);
        }

        return path;
    }

    public static UpdateManifest Sign(string package, string version, string commit, int minSchema, int maxSchema, bool requiresMigration, string keyId, RSA key)
    {
        using var stream = File.OpenRead(package);
        var manifest = new UpdateManifest
        {
            Format = UpdateManifest.CurrentFormat, Product = UpdateManifest.ProductName, Component = UpdateManifest.ServerComponent, Version = version, Tag = "v" + version, Commit = commit,
            Rid = UpdateManifest.RuntimeId, Asset = UpdateManifest.AssetNameFor(version), Size = stream.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(stream)),
            MinSchema = minSchema, MaxSchema = maxSchema, RequiresMigration = requiresMigration, KeyId = keyId,
        };
        var bytes = manifest.ToBytes();
        var directory = Path.GetDirectoryName(package)!;
        File.WriteAllBytes(Path.Combine(directory, UpdateManifest.FileName), bytes);
        File.WriteAllBytes(Path.Combine(directory, UpdateManifest.SignatureFileName), key.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        return manifest;
    }

    public static async Task<UpdateManifest> VerifyAsync(string directory, string version, string commit, int schema, UpdateTrust trust, SemanticVersion? previous = null)
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(directory, UpdateManifest.FileName));
        var signature = await File.ReadAllBytesAsync(Path.Combine(directory, UpdateManifest.SignatureFileName));
        var manifest = UpdateVerifier.Verify(bytes, signature,
            trust, new ReleaseExpectation("v" + version, commit, previous ?? new SemanticVersion(0, 0, 0, "", ""), schema));
        var temporary = Path.Combine(Path.GetTempPath(), "gib-release-" + Guid.NewGuid().ToString("N"));
        try
        {
            await PackageArchive.ExtractAsync(Path.Combine(directory, manifest.Asset), manifest, temporary, CancellationToken.None);
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }

        return manifest;
    }
}
