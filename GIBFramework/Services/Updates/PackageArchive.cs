using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace GIBFramework.Services.Updates;

public static class PackageArchive
{
    public const long MaxUnpackedBytes = 1024L * 1024 * 1024;
    public const int MaxEntries = 20_000;

    private static readonly string[] Required = ["GIBFramework.exe", "GIBFramework.dll", "GIBFramework.deps.json", "GIBFramework.runtimeconfig.json", "web.config", "wwwroot/app/index.html", "wwwroot/app/version.json"];

    private static readonly string[] ForbiddenRoots = ["App_Data", "keys", "evidence", "logs", "efatura-directory"];
    private static readonly string[] ForbiddenExtensions = [".pfx", ".p12", ".key", ".pem", ".bak", ".mdf", ".ldf"];
    private static readonly string[] DeviceNames = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"];

    private static async Task VerifyStreamAsync(Stream stream, UpdateManifest manifest, CancellationToken ct)
    {
        if (stream.Length != manifest.Size) throw new UpdateException("UPDATE_PACKAGE_SIZE", "Paket dosyasının boyutu imzalı tanımla uyuşmuyor.");
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
        if (hash != manifest.Sha256) throw new UpdateException("UPDATE_PACKAGE_HASH", "Paket dosyasının SHA-256 özeti imzalı tanımla uyuşmuyor.");
    }

    public static async Task<IReadOnlyList<string>> ExtractAsync(string package, UpdateManifest manifest, string destination, CancellationToken ct, long maxUnpackedBytes = MaxUnpackedBytes)
    {
        await using var stream = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous);
        await VerifyStreamAsync(stream, manifest, ct);
        stream.Position = 0;
        using var zip = OpenZip(stream);
        var files = Inspect(zip, manifest, maxUnpackedBytes);

        if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any())
            throw new UpdateException("UPDATE_TARGET_NOT_EMPTY", "Paketin açılacağı dizin boş değil.");
        Directory.CreateDirectory(destination);
        long written = 0;
        var buffer = new byte[1 << 20];
        foreach (var entry in zip.Entries.Where(e => !IsDirectory(e)))
        {
            var target = Path.GetFullPath(entry.FullName, destination);
            if (!IsInside(target, destination)) throw Unsafe(entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var source = await entry.OpenAsync(ct);
            await using var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                if ((written += read) > maxUnpackedBytes) throw TooLarge();
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
            }
        }

        CheckVersion(destination, manifest);
        return files;
    }

    public static async Task<byte[]?> InspectAsync(string package, UpdateManifest manifest, CancellationToken ct)
    {
        await using var stream = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous);
        await VerifyStreamAsync(stream, manifest, ct);
        stream.Position = 0;
        using var zip = OpenZip(stream);
        _ = Inspect(zip, manifest, MaxUnpackedBytes);
        if (!manifest.RequiresMigration) return null;
        await using var script = await zip.GetEntry(DatabaseScript.FileName)!.OpenAsync(ct);
        using var buffer = new MemoryStream();
        await script.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    private static ZipArchive OpenZip(Stream stream)
    {
        try
        {
            return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException ex)
        {
            throw new UpdateException("UPDATE_PACKAGE_INVALID", "Paket geçerli bir ZIP dosyası değil.", ex);
        }
    }

    private static List<string> Inspect(ZipArchive zip, UpdateManifest manifest, long maxUnpackedBytes)
    {
        if (zip.Entries.Count > MaxEntries) throw TooLarge();
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName;
            var directory = IsDirectory(entry);
            var parts = (directory ? name[..^1] : name).Split('/');
            // Unix sembolik bağlantısı (S_IFLNK) ve Windows yeniden ayrıştırma noktası.
            var link = ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 || (entry.ExternalAttributes & 0x400) != 0;
            if (link || name.Contains('\\') || name.StartsWith('/') || parts.Any(p => !IsSafeSegment(p))) throw Unsafe(name);
            for (var i = 1; i < parts.Length; i++) directories.Add(string.Join('/', parts[..i]));
            if (directory)
            {
                directories.Add(string.Join('/', parts));
                continue;
            }

            if (!files.Add(name)) throw Unsafe(name);
            if (ForbiddenRoots.Contains(parts[0], StringComparer.OrdinalIgnoreCase)
                || ForbiddenExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)
                || (name.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase) && !name.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase)))
                throw new UpdateException("UPDATE_PACKAGE_CONTENT", $"Paket yayımlanmaması gereken bir dosya içeriyor: {name}.");
            if ((total += entry.Length) > maxUnpackedBytes) throw TooLarge();
        }

        if (files.FirstOrDefault(directories.Contains) is { } clash) throw Unsafe(clash);
        if (Required.FirstOrDefault(r => !files.Contains(r)) is { } missing)
            throw new UpdateException("UPDATE_PACKAGE_CONTENT", $"Paket çalışan bir sunucu dağıtımı değil; eksik dosya: {missing}.");
        if (manifest.RequiresMigration && !zip.Entries.Any(e => e.FullName == DatabaseScript.FileName && e.Length is > 0 and < 16 * 1024 * 1024))
            throw new UpdateException("UPDATE_PACKAGE_CONTENT", $"Paket veritabanı güncellemesi bildiriyor ama {DatabaseScript.FileName} dosyasını içermiyor.");
        return [.. files];
    }

    private static bool IsSafeSegment(string part) =>
        part.Length is > 0 and < 200 && part is not ("." or "..") && !part.EndsWith('.') && !part.EndsWith(' ') && !part.StartsWith(' ')
        && part.All(c => c >= ' ' && c is not (':' or '*' or '?' or '"' or '<' or '>' or '|'))
        && !IsDeviceName(part.Split('.')[0].TrimEnd());

    private static bool IsDeviceName(string stem) => DeviceNames.Contains(stem, StringComparer.OrdinalIgnoreCase)
        || (stem.Length == 4 && char.IsAsciiDigit(stem[3]) && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)));

    private static bool IsDirectory(ZipArchiveEntry entry) => entry.FullName.EndsWith('/');

    public static bool IsInside(string path, string root) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void CheckVersion(string directory, UpdateManifest manifest)
    {
        if (InstalledVersion.Read(directory) is not { } server || server.Core != manifest.Version)
            throw new UpdateException("UPDATE_PACKAGE_VERSION", "Paketteki sunucu sürümü imzalı tanımla uyuşmuyor.");
        if (InstalledVersion.ReadPanel(directory) != manifest.Version)
            throw new UpdateException("UPDATE_PACKAGE_VERSION", "Paketteki panel sürümü imzalı tanımla uyuşmuyor.");
    }

    private static UpdateException Unsafe(string name) => new("UPDATE_PACKAGE_PATH", $"Paket güvenli olmayan veya çakışan bir yol içeriyor: {new string([.. name.Take(80).Select(c => char.IsControl(c) ? '?' : c)])}.");

    private static UpdateException TooLarge() => new("UPDATE_PACKAGE_TOO_LARGE", "Paketin açılmış boyutu veya dosya sayısı izin verilen sınırı aşıyor.");
}

public static class InstalledVersion
{
    public static SemanticVersion? Read(string directory)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "GIBFramework.deps.json")));
            var versions = json.RootElement.GetProperty("libraries").EnumerateObject()
                .Where(l => l.Name.StartsWith("GIBFramework/", StringComparison.Ordinal)).Select(l => l.Name["GIBFramework/".Length..]).ToArray();
            return versions.Length == 1 && SemanticVersion.TryParse(versions[0], out var version) ? version : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    public static string? ReadPanel(string directory)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "wwwroot", "app", "version.json")));
            return json.RootElement.GetProperty("version").GetString();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }
}
