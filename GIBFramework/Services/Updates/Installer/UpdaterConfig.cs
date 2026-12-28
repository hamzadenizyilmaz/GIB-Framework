using System.Net;
using System.Text.Json;

namespace GIBFramework.Services.Updates.Installer;

public sealed record UpdaterConfig
{
    public required string SiteRoot { get; init; }
    public required string WorkRoot { get; init; }

    public required string HealthUrl { get; init; }

    public string? ConnectTo { get; init; }

    public int DrainTimeoutMinutes { get; init; } = 15;
    public int StopTimeoutSeconds { get; init; } = 90;
    public int StartTimeoutSeconds { get; init; } = 180;

    public string? DatabaseConnection { get; init; }
    public string? DatabaseBackupDirectory { get; init; }
    public string[] Preserve { get; init; } = [];
    public TrustedUpdateKey[] TrustedKeys { get; init; } = [];

    public static UpdaterConfig Load(string path)
    {
        try
        {
            var config = JsonSerializer.Deserialize<UpdaterConfig>(File.ReadAllBytes(path), new JsonSerializerOptions(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                ?? throw new JsonException();
            return config.Validate();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new UpdateException("UPDATE_CONFIG_INVALID", $"Yardımcı uygulama ayarı okunamadı: {path}", ex);
        }
    }

    public UpdaterConfig Validate()
    {
        if (!Path.IsPathFullyQualified(SiteRoot) || !Path.IsPathFullyQualified(WorkRoot)) throw Invalid("siteRoot ve workRoot tam yol olmalıdır.");
        var site = Path.TrimEndingDirectorySeparator(Path.GetFullPath(SiteRoot));
        var work = Path.TrimEndingDirectorySeparator(Path.GetFullPath(WorkRoot));
        if (site.Length <= Path.GetPathRoot(site)!.Length) throw Invalid("siteRoot bir sürücü kökü olamaz.");
        if (string.Equals(site, work, StringComparison.OrdinalIgnoreCase) || PackageArchive.IsInside(work, site) || PackageArchive.IsInside(site, work))
            throw Invalid("workRoot web kökünün dışında olmalıdır.");
        if (InstalledVersion.Read(site) is null) throw Invalid("siteRoot içinde kurulu bir GIB Framework sunucusu bulunamadı.");
        if (!Uri.TryCreate(HealthUrl, UriKind.Absolute, out var url) || url.UserInfo.Length > 0
            || !(url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)))
            throw Invalid("healthUrl HTTPS olmalıdır; HTTP yalnız yerel adreste kullanılabilir.");
        if (ConnectTo is not null && !IPAddress.TryParse(ConnectTo, out _)) throw Invalid("connectTo bir IP adresi olmalıdır.");
        if (!string.IsNullOrWhiteSpace(DatabaseBackupDirectory) && !Path.IsPathFullyQualified(DatabaseBackupDirectory)) throw Invalid("databaseBackupDirectory, SQL Server'ın yazabildiği tam bir yol olmalıdır.");
        if (DrainTimeoutMinutes is < 1 or > 240 || StopTimeoutSeconds is < 5 or > 900 || StartTimeoutSeconds is < 10 or > 1800) throw Invalid("Zaman aşımı değerleri izin verilen aralıkta değil.");
        return this with { SiteRoot = site, WorkRoot = work };
    }

    private static UpdateException Invalid(string message) => new("UPDATE_CONFIG_INVALID", message);
}
