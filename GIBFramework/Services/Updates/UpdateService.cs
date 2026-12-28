using GIBFramework.DAL;
using GIBFramework.Infrastructure.Tenancy;
using GIBFramework.Models.Audit;

namespace GIBFramework.Services.Updates;

public enum UpdateAvailability
{
    Unknown,
    UpToDate,
    Available,
    NoPackage,
}

public sealed record UpdateCheckState(string? ETag, UpdateChannel Channel, ReleaseInfo? Candidate, DateTimeOffset? LastSuccessAt, DateTimeOffset? LastAttemptAt,
    string? ErrorCode, string? ErrorMessage, DateTimeOffset? RetryAt, Guid? LastAuditedJob)
{
    public static UpdateCheckState Empty { get; } = new(null, UpdateChannel.Stable, null, null, null, null, null, null, null);
}

public sealed record StagedPackage(long ReleaseId, string Tag, string Version, string Commit, string Sha256, long Size, int MinSchema, int MaxSchema, DateTimeOffset VerifiedAt, bool DatabaseChange = false);

public enum StagePhase
{
    Downloading,
    Verifying,
    Verified,
    Failed,
}

public sealed record StageOperation(Guid Id, long ReleaseId, string Version, StagePhase Phase, int Progress, string? ErrorCode, string? Message, DateTimeOffset StartedAt, DateTimeOffset UpdatedAt)
{
    public bool IsFinished => Phase is StagePhase.Verified or StagePhase.Failed;
}

public sealed class UpdateService(UpdateEnvironment environment, UpdatePolicyStore policies, GitHubReleaseClient client, IServiceScopeFactory scopes, IHostEnvironment host,
    IHostApplicationLifetime lifetime, IClock clock, ILogger<UpdateService> logger)
{
    private static readonly TimeSpan HelperFreshness = TimeSpan.FromMinutes(3);
    private readonly string _stateFile = Path.Combine(host.ContentRootPath, "App_Data", "update-state.json");
    private readonly string _stageFile = Path.Combine(host.ContentRootPath, "App_Data", "update-stage.json");
    private readonly object _sync = new();
    private Task<UpdateCheckState>? _check;
    private Task? _stageTask;
    private UpdateCheckState? _state;
    private StageOperation? _stage;

    public UpdatePolicy Policy => policies.Get();

    public UpdatePolicy SavePolicy(UpdatePolicy policy)
    {
        var saved = policies.Save(policy);
        Wake();
        return saved;
    }

    public SemaphoreSlim WakeSignal { get; } = new(0, 1);

    private void Wake()
    {
        lock (_sync)
        {
            if (WakeSignal.CurrentCount == 0) WakeSignal.Release();
        }
    }

    public (DateTimeOffset Start, DateTimeOffset End) NextWindow() => Policy.NextWindow(clock.UtcNow);

    public UpdateCheckState State
    {
        get { lock (_sync) return _state ??= UpdateWorkspace.Read<UpdateCheckState>(_stateFile) ?? UpdateCheckState.Empty; }
    }

    public bool IsChecking
    {
        get { lock (_sync) return _check is { IsCompleted: false }; }
    }

    public StageOperation? Stage
    {
        get
        {
            lock (_sync)
            {
                _stage ??= UpdateWorkspace.Read<StageOperation>(_stageFile);
                if (_stage is { IsFinished: false } && _stageTask is null)
                    SaveStage(_stage with { Phase = StagePhase.Failed, ErrorCode = "UPDATE_DOWNLOAD_INTERRUPTED", Message = "İndirme, uygulama yeniden başladığı için yarıda kaldı.", UpdatedAt = clock.UtcNow });
                return _stage;
            }
        }
    }

    public UpdateAvailability Availability
    {
        get
        {
            var state = State;
            if (state.LastSuccessAt is null) return UpdateAvailability.Unknown;
            if (state.Candidate is not { } release || !SemanticVersion.TryParseTag(release.Tag, out var version) || version.CompareTo(environment.InstalledVersion) <= 0) return UpdateAvailability.UpToDate;
            return PackageProblem(release) is null ? UpdateAvailability.Available : UpdateAvailability.NoPackage;
        }
    }

    public string? PackageProblem(ReleaseInfo release)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (!SemanticVersion.TryParseTag(release.Tag, out var version)) return "Yayın etiketi geçerli bir sürüm değil.";
        foreach (var name in new[] { UpdateManifest.AssetNameFor(version.Core), UpdateManifest.FileName, UpdateManifest.SignatureFileName })
        {
            var matches = release.Assets.Where(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches is not [{ Uploaded: true, Size: > 0 } asset] || asset.Name != name) return $"Kurulabilir paket yok. Yayında tek ve tam bir {name} dosyası bulunmuyor.";
            if (asset.DownloadUrl != environment.Source.AssetUrl(release.Tag, name).AbsoluteUri) return $"Kurulabilir paket yok. {name} beklenmeyen bir adreste.";
        }

        return null;
    }

    public Task<UpdateCheckState> CheckAsync()
    {
        environment.RequireWorkspace();
        lock (_sync)
        {
            if (_check is { IsCompleted: false }) return _check;
            if (State.RetryAt > clock.UtcNow) return Task.FromResult(State);
            return _check = Task.Run(() => RunCheckAsync(lifetime.ApplicationStopping));
        }
    }

    private async Task<UpdateCheckState> RunCheckAsync(CancellationToken ct)
    {
        var policy = Policy;
        var previous = State;
        var cached = previous.Channel == policy.Channel && previous.LastSuccessAt is not null;
        try
        {
            var prereleases = policy.Channel == UpdateChannel.Prerelease;
            var result = await client.QueryAsync(prereleases, cached ? previous.ETag : null, ct);
            var candidate = result.Releases is null ? previous.Candidate : Select(result.Releases, prereleases);
            Wake();
            return SaveState(previous with
            {
                ETag = result.ETag, Channel = policy.Channel, Candidate = candidate, LastSuccessAt = clock.UtcNow, LastAttemptAt = clock.UtcNow, ErrorCode = null, ErrorMessage = null, RetryAt = null,
            });
        }
        catch (UpdateSourceException ex)
        {
            logger.LogWarning("Güncelleme denetimi başarısız: {Code}", ex.Code);
            var kept = cached ? previous : previous with { ETag = null, Channel = policy.Channel, Candidate = null, LastSuccessAt = null };
            return SaveState(kept with { LastAttemptAt = clock.UtcNow, ErrorCode = ex.Code, ErrorMessage = ex.Message, RetryAt = ex.RetryAt });
        }
    }

    internal static ReleaseInfo? Select(IEnumerable<ReleaseInfo> releases, bool includePrereleases) => releases
        .Where(r => !r.Draft)
        .Select(r => (Release: r, Version: SemanticVersion.TryParseTag(r.Tag, out var v) ? v : null))
        .Where(r => r.Version is not null && (includePrereleases || (!r.Release.Prerelease && !r.Version.IsPrerelease)))
        .OrderByDescending(r => r.Version).ThenByDescending(r => r.Release.Id)
        .Select(r => r.Release).FirstOrDefault();

    public StagedPackage? FindStaged(string? tag)
    {
        if (environment.Workspace is not { } workspace || tag is null || !SemanticVersion.TryParseTag(tag, out _)) return null;
        return UpdateWorkspace.Read<StagedPackage>(Path.Combine(workspace.PackageDirectory(tag), "verified.json")) is { } staged && staged.Tag == tag ? staged : null;
    }

    public async Task<StageOperation> StartStageAsync(long releaseId, CancellationToken ct)
    {
        var workspace = environment.RequireWorkspace();
        if (Policy.Mode is UpdateMode.Off or UpdateMode.Notify) throw new UpdateException("UPDATE_NOTIFY_ONLY", "Güncelleme yalnız bildirim olarak ayarlı. İndirmek için kurulum biçimini değiştirin.");
        if (!environment.Trust.HasKeys) throw new UpdateException("UPDATE_TRUST_MISSING", "Güvenilen yayın anahtarı tanımlı değil. Yalnız yeni sürüm bildirimi çalışır.");
        if (State.Candidate is not { } release || release.Id != releaseId) throw new NotFoundException("Yayın bulunamadı. Güncellemeleri yeniden denetleyin.");
        if (Availability != UpdateAvailability.Available) throw new UpdateException("UPDATE_NO_PACKAGE", PackageProblem(release) ?? "Bu yayın kurulu sürümden yeni değil.");

        var schema = (await ReadDatabaseAsync(ct)).Schema;
        lock (_sync)
        {
            if (Stage is { IsFinished: false } running)
                return running.ReleaseId == releaseId ? running : throw new UpdateException("UPDATE_IN_PROGRESS", "Başka bir paket indiriliyor.");
            if (Stage is { Phase: StagePhase.Verified } done && done.ReleaseId == releaseId && FindStaged(release.Tag) is not null) return done;
            SemanticVersion.TryParseTag(release.Tag, out var version);
            var operation = new StageOperation(Guid.CreateVersion7(clock.UtcNow), releaseId, version.Core, StagePhase.Downloading, 0, null, null, clock.UtcNow, clock.UtcNow);
            SaveStage(operation);
            _stageTask = Task.Run(() => RunStageAsync(workspace, release, schema, lifetime.ApplicationStopping));
            return operation;
        }
    }

    private async Task RunStageAsync(UpdateWorkspace workspace, ReleaseInfo release, int schema, CancellationToken ct)
    {
        var temporary = Path.Combine(workspace.Packages, "." + Guid.NewGuid().ToString("N"));
        try
        {
            await using var guard = await LockAsync(ct);
            var commit = await client.ResolveTagCommitAsync(release.Tag, ct);
            var manifestBytes = await client.DownloadSmallAsync(release.Tag, UpdateManifest.FileName, UpdateManifest.MaxBytes, ct);
            var signature = await client.DownloadSmallAsync(release.Tag, UpdateManifest.SignatureFileName, 4096, ct);
            var manifest = UpdateVerifier.Verify(manifestBytes, signature, environment.Trust, new ReleaseExpectation(release.Tag, commit, environment.InstalledVersion, schema));
            if (release.Assets.Single(a => a.Name == manifest.Asset).Size != manifest.Size) throw new UpdateException("UPDATE_PACKAGE_SIZE", "Yayındaki dosyanın boyutu imzalı tanımla uyuşmuyor.");

            Directory.CreateDirectory(temporary);
            if (new DriveInfo(Path.GetPathRoot(temporary)!).AvailableFreeSpace < manifest.Size * 6)
                throw new UpdateException("UPDATE_DISK_SPACE", $"İndirme ve kurulum için en az {manifest.Size * 6 / 1024 / 1024} MB boş disk alanı gerekiyor.");
            var file = Path.Combine(temporary, manifest.Asset);
            var reported = 0;
            await client.DownloadPackageAsync(release.Tag, manifest.Asset, manifest.Size, file, new Progress(bytes =>
            {
                var percent = (int)(bytes * 95 / manifest.Size);
                if (percent < reported + 5) return;
                reported = percent;
                UpdateStage(StagePhase.Downloading, percent);
            }), ct);
            UpdateStage(StagePhase.Verifying, 96);
            var script = await PackageArchive.InspectAsync(file, manifest, ct);
            var databaseChange = script is not null && !DatabaseScript.IsApplied(host.ContentRootPath, script, schema, manifest.MaxSchema);
            await File.WriteAllBytesAsync(Path.Combine(temporary, UpdateManifest.FileName), manifestBytes, ct);
            await File.WriteAllBytesAsync(Path.Combine(temporary, UpdateManifest.SignatureFileName), signature, ct);
            UpdateWorkspace.Write(Path.Combine(temporary, "verified.json"),
                new StagedPackage(release.Id, release.Tag, manifest.Version, commit, manifest.Sha256, manifest.Size, manifest.MinSchema, manifest.MaxSchema, clock.UtcNow, databaseChange));

            var target = workspace.PackageDirectory(release.Tag);
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.Move(temporary, target);
            foreach (var old in Directory.EnumerateDirectories(workspace.Packages).Where(d => !string.Equals(d, target, StringComparison.OrdinalIgnoreCase))) Directory.Delete(old, recursive: true);
            UpdateStage(StagePhase.Verified, 100);
            Wake();
        }
        catch (Exception ex)
        {
            var (code, message) = ex switch
            {
                UpdateException known => (known.Code, known.Message),
                UpdateSourceException source => (source.Code, source.Message),
                ConflictException => ("UPDATE_IN_PROGRESS", "Başka bir uygulama örneği güncelleme işlemi yürütüyor."),
                OperationCanceledException => ("UPDATE_DOWNLOAD_INTERRUPTED", "İndirme iptal edildi."),
                IOException or UnauthorizedAccessException => ("UPDATE_FILE_ACCESS", "Güncelleme dizinine yazılamadı. Disk alanını ve dizin yetkisini denetleyin."),
                _ => ("UPDATE_UNEXPECTED", "Paket indirilemedi."),
            };
            logger.LogWarning("Güncelleme paketi hazırlanamadı ({Code}, {ErrorType}).", code, ex.GetType().Name);
            if (Directory.Exists(temporary)) TryDelete(temporary);
            UpdateStage(StagePhase.Failed, 0, code, message);
        }
    }

    public UpdaterHeartbeat? Helper =>
        environment.Workspace is { } w && UpdateWorkspace.Read<UpdaterHeartbeat>(w.HeartbeatFile) is { } beat && clock.UtcNow - beat.UpdatedAt < HelperFreshness ? beat : null;

    public IReadOnlyList<(UpdateJobRequest Request, UpdateJobStatus? Status)> Jobs => environment.Workspace?.ListJobs() ?? [];

    public string? PreviousVersion => Jobs.FirstOrDefault(j => j.Status is { Phase: UpdatePhase.Succeeded }).Request is { } last
        && last.Version == environment.InstalledVersion.Core && Directory.Exists(Path.Combine(environment.Workspace!.Backups, last.Id.ToString("N"), "files")) ? last.FromVersion : null;

    public string? ReturnableVersion
    {
        get
        {
            if (PreviousVersion is not { } version) return null;
            var last = Jobs.First(j => j.Status is { Phase: UpdatePhase.Succeeded }).Request.Id.ToString("N");
            var database = UpdateWorkspace.Read<DatabaseBackup>(Path.Combine(environment.Workspace!.Backups, last, DatabaseBackup.FileName));
            return database is null || database.SchemaBefore == database.SchemaAfter ? version : null;
        }
    }

    public Task<UpdateJobRequest> InstallAsync(long releaseId, bool inWindow, string user, CancellationToken ct)
    {
        environment.RequireWorkspace();
        if (Policy.Mode is UpdateMode.Off or UpdateMode.Notify) throw new UpdateException("UPDATE_NOTIFY_ONLY", "Güncelleme yalnız bildirim olarak ayarlı. Kurmak için kurulum biçimini değiştirin.");
        var staged = FindStaged(State.Candidate?.Tag);
        if (staged is null || staged.ReleaseId != releaseId) throw new UpdateException("UPDATE_PACKAGE_MISSING", "Doğrulanmış paket bulunamadı. Önce paketi indirip doğrulayın.");
        if (staged.DatabaseChange && Helper?.DatabaseProblem is { } problem) throw new UpdateException("UPDATE_DATABASE_ACCESS", problem);
        return QueueAsync(UpdateJobKind.Install, staged.Tag, staged.Version, staged.Commit, inWindow, user, automatic: false, ct);
    }

    public async Task<UpdateJobRequest> RollBackAsync(string user, CancellationToken ct)
    {
        environment.RequireWorkspace();
        var version = PreviousVersion ?? throw new UpdateException("UPDATE_NO_PREVIOUS", "Geri dönülecek önceki kurulum yok.");
        if (Jobs.First(j => j.Status is { Phase: UpdatePhase.Succeeded }).Request.CurrentSchema != (await ReadDatabaseAsync(ct)).Schema)
            throw new UpdateException("UPDATE_ROLLBACK_INCOMPATIBLE", "Son güncelleme veritabanı şemasını yükseltti; önceki sürüme panelden dönülemez. docs/guncelleme.md içindeki kurtarma adımlarını izleyin.");
        return await QueueAsync(UpdateJobKind.Rollback, "v" + version, version, string.Empty, inWindow: false, user, automatic: false, ct);
    }

    private async Task<UpdateJobRequest> QueueAsync(UpdateJobKind kind, string tag, string version, string commit, bool inWindow, string user, bool automatic, CancellationToken ct)
    {
        var workspace = environment.RequireWorkspace();
        if (Helper is not { } helper) throw new UpdateException("UPDATE_HELPER_UNAVAILABLE", "Kurulum yardımcısı çalışmıyor. docs/guncelleme.md içindeki kurulum veya elle dağıtım adımlarını izleyin.");
        if (!helper.CanInstall) throw new UpdateException("UPDATE_HELPER_UNAVAILABLE", $"Kurulum yardımcısı kurulum yapamıyor: {helper.Problem}");
        var database = await ReadDatabaseAsync(ct);
        await using var guard = await LockAsync(ct);
        var now = clock.UtcNow;
        var window = inWindow ? Policy.NextWindow(now) : (Start: now, End: now.AddHours(1));
        if (Jobs.FirstOrDefault(j => j.Status is not { IsFinished: true }).Request is { } active)
        {
            if (active.Kind == kind && active.Version == version && active.NotBefore > now == window.Start > now) return active;
            throw new ConflictException("UPDATE_IN_PROGRESS", $"{active.Version} sürümü için başka bir kurulum işlemi bekliyor veya sürüyor.");
        }

        if (File.Exists(workspace.MaintenanceFile)) throw new ConflictException("UPDATE_IN_PROGRESS", "Önceki işlemin bakım durumu kaldırılmamış. Önce kurtarma adımlarını tamamlayın.");
        var request = new UpdateJobRequest(Guid.CreateVersion7(now), kind, tag, version, commit, environment.InstalledVersion.Core, database.Schema, user, automatic, now, window.Start, window.End, database.Key);
        UpdateWorkspace.Write(workspace.RequestFile(request.Id), request);
        return request;
    }

    internal async Task RunAutomaticAsync(CancellationToken ct)
    {
        await AuditFinishedJobAsync(ct);
        if (Policy.Mode != UpdateMode.Automatic || Availability != UpdateAvailability.Available || State.Candidate is not { } release
            || !environment.Trust.HasKeys || Helper is not { CanInstall: true } || !SemanticVersion.TryParseTag(release.Tag, out var version)) return;
        var installed = environment.InstalledVersion;
        if (version.IsPrerelease || release.Prerelease || version.Major != installed.Major || version.Minor != installed.Minor) return;
        if (Jobs.Any(j => j.Status is not { IsFinished: true } || (j.Request.Version == version.Core && j.Status.Phase != UpdatePhase.Postponed))) return;
        if (FindStaged(release.Tag) is not { } staged)
        {
            if (Stage is not { } stage || stage.ReleaseId != release.Id || (stage.Phase == StagePhase.Failed && clock.UtcNow - stage.UpdatedAt > TimeSpan.FromHours(6)))
                await StartStageAsync(release.Id, ct);
            return;
        }

        if (staged.DatabaseChange) return;
        var request = await QueueAsync(UpdateJobKind.Install, staged.Tag, staged.Version, staged.Commit, inWindow: true, "system", automatic: true, ct);
        await AuditAsync("SYSTEM_UPDATE_QUEUED", request.Version, "Success", new { request.Id, request.Automatic, request.NotBefore }, null, ct);
    }

    private async Task AuditFinishedJobAsync(CancellationToken ct)
    {
        var last = Jobs.FirstOrDefault(j => j.Status is { IsFinished: true });
        if (last.Status is not { } status || status.Id == State.LastAuditedJob) return;
        await AuditAsync("SYSTEM_UPDATE_FINISHED", last.Request.Version, status.Phase == UpdatePhase.Succeeded ? "Success" : "Failure",
            new { status.Id, last.Request.Kind, status.Phase, last.Request.FromVersion, last.Request.Automatic }, status.ErrorCode, ct);
        SaveState(State with { LastAuditedJob = status.Id });
    }

    private async Task AuditAsync(string action, string version, string result, object data, string? reason, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (!scope.ServiceProvider.GetRequiredService<DatabaseInitialization>().Ready) return;
        scope.ServiceProvider.GetRequiredService<RequestTenantContext>().UseSystem();
        await scope.ServiceProvider.GetRequiredService<IAuditTrail>().AppendSystemAsync(Guid.Empty, new AuditEntry(action, "SystemUpdate", version, result, data, reason), null, ct);
    }

    private async Task<DatabaseIdentity> ReadDatabaseAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await using var conn = await scope.ServiceProvider.GetRequiredService<SqlConnectionFactory>().OpenSystemAsync(ct);
        return await DatabaseIdentity.ReadAsync(conn, ct);
    }

    private async Task<IAsyncDisposable> LockAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SqlConnectionFactory>().AcquireTenantLockAsync(Guid.Empty, "system-update", ct);
    }

    private UpdateCheckState SaveState(UpdateCheckState state)
    {
        lock (_sync)
        {
            UpdateWorkspace.Write(_stateFile, state);
            return _state = state;
        }
    }

    private void SaveStage(StageOperation stage)
    {
        lock (_sync)
        {
            UpdateWorkspace.Write(_stageFile, stage);
            _stage = stage;
        }
    }

    private void UpdateStage(StagePhase phase, int progress, string? code = null, string? message = null)
    {
        lock (_sync) SaveStage(_stage! with { Phase = phase, Progress = progress, ErrorCode = code, Message = message, UpdatedAt = clock.UtcNow });
    }

    private static void TryDelete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Yarım indirme sonraki başarılı indirmede temizlenir.
        }
    }

    private sealed class Progress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
