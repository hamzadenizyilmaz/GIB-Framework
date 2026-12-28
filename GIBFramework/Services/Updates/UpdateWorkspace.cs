using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GIBFramework.Services.Updates;

public enum UpdateJobKind
{
    Install,
    Rollback,
}

public enum UpdatePhase
{
    Queued,
    Checking,
    Extracting,
    Draining,
    Stopping,
    UpdatingDatabase,
    Replacing,
    Starting,
    Verifying,
    RollingBack,
    Succeeded,
    RolledBack,
    Postponed,
    Failed,
    RollbackFailed,
}

public sealed record UpdateJobRequest(Guid Id, UpdateJobKind Kind, string Tag, string Version, string Commit, string FromVersion, int CurrentSchema, string RequestedBy,
    bool Automatic, DateTimeOffset RequestedAt, DateTimeOffset NotBefore, DateTimeOffset? NotAfter, string? DatabaseKey = null);

public sealed record UpdatePhaseEntry(UpdatePhase Phase, DateTimeOffset At);

public sealed record UpdateJobStatus(Guid Id, UpdatePhase Phase, int Progress, string? ErrorCode, string? Message, IReadOnlyList<UpdatePhaseEntry> History, DateTimeOffset UpdatedAt)
{
    public bool IsFinished => Phase is UpdatePhase.Succeeded or UpdatePhase.RolledBack or UpdatePhase.Postponed or UpdatePhase.Failed or UpdatePhase.RollbackFailed;
}

public sealed record InstanceState(Guid InstanceId, string Version, string? PanelVersion, DateTimeOffset StartedAt, DateTimeOffset UpdatedAt, Guid? DrainingJob, bool Idle, string? BusyReason);

public sealed record MaintenanceMarker(Guid JobId, DateTimeOffset Since);

public sealed record UpdaterHeartbeat(string Version, bool CanInstall, string? Problem, DateTimeOffset UpdatedAt, string? DatabaseProblem = null);

public sealed record DatabaseBackup(string File, int SchemaBefore, int SchemaAfter, DateTimeOffset At)
{
    public const string FileName = "database.json";
}

public sealed class UpdateWorkspace
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public UpdateWorkspace(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public string Root { get; }
    public string Packages => Path.Combine(Root, "packages");
    public string Jobs => Path.Combine(Root, "jobs");
    public string Versions => Path.Combine(Root, "versions");
    public string Backups => Path.Combine(Root, "backups");
    public string Instances => Path.Combine(Root, "instances");
    public string MaintenanceFile => Path.Combine(Root, "maintenance.json");
    public string HeartbeatFile => Path.Combine(Root, "updater.json");
    public string LockFile => Path.Combine(Root, "updater.lock");

    public string PackageDirectory(string tag) => SemanticVersion.TryParseTag(tag, out var version)
        ? Path.Combine(Packages, version.Core)
        : throw new UpdateException("UPDATE_TAG_INVALID", "Yayın etiketi geçerli bir sürüm değil.");

    public string JobDirectory(Guid id) => Path.Combine(Jobs, id.ToString("N"));
    public string RequestFile(Guid id) => Path.Combine(JobDirectory(id), "request.json");
    public string StatusFile(Guid id) => Path.Combine(JobDirectory(id), "status.json");

    public UpdateJobRequest? ReadRequest(Guid id) => Read<UpdateJobRequest>(RequestFile(id));

    public UpdateJobStatus? ReadStatus(Guid id) => Read<UpdateJobStatus>(StatusFile(id));

    public IReadOnlyList<(UpdateJobRequest Request, UpdateJobStatus? Status)> ListJobs()
    {
        if (!Directory.Exists(Jobs)) return [];
        return [.. Directory.EnumerateDirectories(Jobs)
            .Select(d => Guid.TryParseExact(Path.GetFileName(d), "N", out var id) ? ReadRequest(id) is { } r && r.Id == id ? r : null : null)
            .OfType<UpdateJobRequest>().OrderByDescending(r => r.RequestedAt).ThenByDescending(r => r.Id).Select(r => (r, ReadStatus(r.Id)))];
    }

    public IReadOnlyList<InstanceState> ReadInstances() => Directory.Exists(Instances)
        ? [.. Directory.EnumerateFiles(Instances, "*.json").Select(Read<InstanceState>).OfType<InstanceState>()]
        : [];

    public static T? Read<T>(string path) where T : class
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return JsonSerializer.Deserialize<T>(stream, Json);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException)
            {
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5)
            {
                Thread.Sleep(20 * (attempt + 1));
            }
        }
    }

    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var staging = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, Json);
                stream.Flush(flushToDisk: true);
            }

            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(staging, path, overwrite: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5)
                {
                    Thread.Sleep(20 * (attempt + 1));
                }
            }
        }
        finally
        {
            if (File.Exists(staging)) File.Delete(staging);
        }
    }
}
