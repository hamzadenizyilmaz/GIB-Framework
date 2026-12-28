namespace GIBFramework.Services.Updates;

public sealed record ReleaseExpectation(string Tag, string TagCommit, SemanticVersion Installed, int CurrentSchema);

public static class UpdateVerifier
{
    public const long MaxPackageBytes = 512L * 1024 * 1024;

    public static UpdateManifest Verify(ReadOnlySpan<byte> manifestBytes, ReadOnlySpan<byte> signature, UpdateTrust trust, ReleaseExpectation expected)
    {
        ArgumentNullException.ThrowIfNull(trust);
        ArgumentNullException.ThrowIfNull(expected);
        var manifest = UpdateManifest.Parse(manifestBytes);
        trust.Verify(manifestBytes, signature, manifest.KeyId);

        if (manifest.Format != UpdateManifest.CurrentFormat) throw Mismatch("paket biçimi");
        if (manifest.Product != UpdateManifest.ProductName) throw Mismatch("ürün");
        if (manifest.Component != UpdateManifest.ServerComponent) throw Mismatch("bileşen");
        if (manifest.Rid != UpdateManifest.RuntimeId) throw new UpdateException("UPDATE_PLATFORM", $"Paket bu platform için değil: {manifest.Rid}.");
        if (!SemanticVersion.TryParse(manifest.Version, out var version) || version.Build.Length > 0) throw Mismatch("sürüm");
        if (manifest.Tag != expected.Tag || !SemanticVersion.TryParseTag(manifest.Tag, out var tag) || tag != version) throw Mismatch("etiket");
        if (manifest.Commit is not { Length: 40 } || !manifest.Commit.All(char.IsAsciiHexDigitLower) || manifest.Commit != expected.TagCommit) throw Mismatch("kaynak commit");
        if (manifest.Asset != UpdateManifest.AssetNameFor(manifest.Version)) throw Mismatch("dosya adı");
        if (manifest.Size is <= 0 or > MaxPackageBytes) throw Mismatch("dosya boyutu");
        if (manifest.Sha256 is not { Length: 64 } || !manifest.Sha256.All(char.IsAsciiHexDigitLower)) throw Mismatch("SHA-256 özeti");
        if (manifest.MinSchema <= 0 || manifest.MaxSchema < manifest.MinSchema) throw Mismatch("şema aralığı");
        if (version.CompareTo(expected.Installed) <= 0)
            throw new UpdateException("UPDATE_NOT_NEWER", $"Paket sürümü ({version.Core}) kurulu sürümden ({expected.Installed.Core}) yeni değil.");
        if (expected.CurrentSchema < manifest.MinSchema || expected.CurrentSchema > manifest.MaxSchema)
            throw new UpdateException("UPDATE_SCHEMA_INCOMPATIBLE", $"Paket {manifest.MinSchema}-{manifest.MaxSchema} şemasını destekliyor; kurulu şema {expected.CurrentSchema}.");
        return manifest;
    }

    private static UpdateException Mismatch(string field) => new("UPDATE_MANIFEST_MISMATCH", $"Paket tanımı yayınla uyuşmuyor: {field}.");
}
