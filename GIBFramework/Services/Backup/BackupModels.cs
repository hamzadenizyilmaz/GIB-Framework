namespace GIBFramework.Services.Backup;

public enum BackupProviderKind
{
    LocalDisk,
    AmazonS3,
    CloudflareR2,
    MinIO,
    BackblazeB2,
    Wasabi,
    AzureBlob,
    GoogleCloudStorage,
    Sftp,
    Ftps,
    SftpFtps,
    NasSmb,
    WebDav,
}

public sealed record BackupProviderMeta(
    BackupProviderKind Kind,
    string Label,
    string Description,
    string Category,
    bool NeedsBucketOrShare,
    bool NeedsEndpoint,
    bool NeedsCredentials);

public sealed record BackupConfigSettings(
    string? DirectoryPath,
    string? EndpointUrl,
    string? Region,
    string? BucketName,
    string? PathPrefix,
    string? AccessKey,
    string? AccountName,
    string? Host,
    int? Port,
    string? Protocol,
    string? Username,
    string? SharePath,
    string? WebDavUrl,
    bool ForcePathStyle = true,
    bool UseSsl = true,
    string? HostKeyFingerprint = null);

public sealed record BackupConfigView(
    Guid Id,
    string Name,
    BackupProviderKind Provider,
    string ProviderLabel,
    bool IsEnabled,
    bool IsDefault,
    string? ScheduleCron,
    int RetentionCount,
    bool IncludeDatabase,
    bool IncludeVault,
    bool IncludeConfig,
    bool EncryptArchive,
    BackupConfigSettings Settings,
    bool HasSecret,
    DateTimeOffset? LastRunAt,
    string? LastStatus,
    string CreatedBy,
    DateTimeOffset UpdatedAt,
    bool HasEncryptionPassphrase = false);

public sealed record SaveBackupConfigRequest(
    string Name,
    BackupProviderKind Provider,
    bool IsEnabled,
    bool IsDefault,
    string? ScheduleCron,
    int RetentionCount,
    bool IncludeDatabase,
    bool IncludeVault,
    bool IncludeConfig,
    bool EncryptArchive,
    BackupConfigSettings Settings,
    string? SecretKeyOrPassword,
    string? EncryptionPassphrase);

public sealed record BackupRunView(
    Guid Id,
    Guid? ConfigId,
    string ConfigName,
    string Provider,
    string Kind,
    string Scope,
    string Status,
    string FileName,
    string? RemoteKey,
    long SizeBytes,
    string? Sha256,
    bool Encrypted,
    int TableCount,
    long RecordCount,
    string? Details,
    string? ErrorMessage,
    string CreatedBy,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt);

public sealed record RunBackupRequest(Guid? ConfigId, string Scope, string? EncryptionPassphrase);

public sealed record RestoreBackupRequest(string Scope, string? EncryptionPassphrase, bool RestoreAuditEvents = false, bool ConfirmMerge = false, bool RestoreSecuritySettings = false);

public static class BackupProviderCatalog
{
    public static IReadOnlyList<BackupProviderMeta> All { get; } =
    [
        new(BackupProviderKind.LocalDisk, "Yerel Disk", "Sunucu üzerindeki fiziksel disk veya klasör", "Yerel / Ağ", false, false, false),
        new(BackupProviderKind.AmazonS3, "Amazon S3", "AWS nesne tabanlı depolama", "Bulut / S3", true, false, true),
        new(BackupProviderKind.CloudflareR2, "Cloudflare R2", "S3 uyumlu nesne tabanlı depolama", "Bulut / S3", true, true, true),
        new(BackupProviderKind.MinIO, "MinIO", "Self-hosted S3 uyumlu depolama", "Bulut / S3", true, true, true),
        new(BackupProviderKind.BackblazeB2, "Backblaze B2", "Bulut tabanlı nesne depolama", "Bulut / S3", true, true, true),
        new(BackupProviderKind.Wasabi, "Wasabi", "S3 uyumlu bulut depolama", "Bulut / S3", true, true, true),
        new(BackupProviderKind.AzureBlob, "Azure Blob Storage", "Microsoft Azure depolama", "Bulut", true, false, true),
        new(BackupProviderKind.GoogleCloudStorage, "Google Cloud Storage", "Google Cloud nesne depolama", "Bulut", true, false, true),
        new(BackupProviderKind.Sftp, "SFTP (SSH)", "SSH tabanlı şifreli uzak dosya sunucusu", "Sunucu", false, true, true),
        new(BackupProviderKind.Ftps, "FTPS (TLS)", "SSL/TLS şifreli FTP dosya sunucusu", "Sunucu", false, true, true),
        new(BackupProviderKind.NasSmb, "NAS / SMB", "Yerel ağ üzerinden depolama", "Yerel / Ağ", true, false, false),
        new(BackupProviderKind.WebDav, "WebDAV", "Nextcloud ve uyumlu dosya sunucuları", "Sunucu", false, true, true),
    ];

    public static string LabelOf(BackupProviderKind kind) => kind switch
    {
        BackupProviderKind.SftpFtps => "SFTP / FTPS",
        _ => All.FirstOrDefault(p => p.Kind == kind)?.Label ?? kind.ToString(),
    };
}
