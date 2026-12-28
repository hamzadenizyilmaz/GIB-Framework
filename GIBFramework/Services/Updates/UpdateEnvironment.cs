namespace GIBFramework.Services.Updates;

public sealed class UpdateEnvironment
{
    public UpdateEnvironment(UpdateOptions options, IHostEnvironment host, ILogger<UpdateEnvironment> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(host);
        var informational = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(UpdateEnvironment).Assembly)?.InformationalVersion;
        InstalledVersion = SemanticVersion.TryParse(informational, out var version) ? version : throw new InvalidOperationException("Derleme sürümü SemVer biçiminde değil.");
        PanelVersion = Updates.InstalledVersion.ReadPanel(host.ContentRootPath);
        Source = UpdateSource.GitHub;
        if (!options.Enabled) return;
        try
        {
            var root = string.IsNullOrWhiteSpace(options.WorkRoot) ? Path.Combine("..", "gibframework-updates") : options.WorkRoot;
            root = Path.GetFullPath(root, host.ContentRootPath);
            if (string.Equals(root, Path.TrimEndingDirectorySeparator(host.ContentRootPath), StringComparison.OrdinalIgnoreCase) || PackageArchive.IsInside(root, host.ContentRootPath))
                throw new UpdateException("UPDATE_CONFIG_INVALID", "Updates:WorkRoot web kökünün dışında olmalıdır.");
            Trust = UpdateTrust.Load(options.TrustedKeys);
            if (!string.IsNullOrWhiteSpace(options.DevelopmentSourceUrl)) Source = UpdateSource.Development(options.DevelopmentSourceUrl, host);
            Workspace = new UpdateWorkspace(root);
        }
        catch (Exception ex) when (ex is UpdateException or ArgumentException or NotSupportedException or IOException)
        {
            Problem = ex.Message;
            logger.LogError("Güncelleme ayarı geçersiz; güncelleme işlemleri kapatıldı: {Reason}", ex.Message);
        }
    }

    public SemanticVersion InstalledVersion { get; }
    public string? PanelVersion { get; }
    public UpdateWorkspace? Workspace { get; }
    public UpdateTrust Trust { get; } = new([]);
    public UpdateSource Source { get; }
    public string? Problem { get; }

    public UpdateWorkspace RequireWorkspace() => Workspace
        ?? throw new UpdateException("UPDATE_DISABLED", Problem ?? "Güncelleme bu sunucuda kapatılmış (Updates:Enabled=false).");
}
