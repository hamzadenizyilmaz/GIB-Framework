namespace GIBFramework.Services.Updates.Installer;

public sealed record BlockedPackage(string Version, string Commit, string ErrorCode, DateTimeOffset At);

public sealed class UpdateEngine(UpdaterConfig config, IApplicationControl application, IHealthProbe health, IDatabaseUpgrade database, UpdateTrust trust, TimeProvider time, Action<string> log)
{
    public static readonly TimeSpan InstanceFreshness = TimeSpan.FromSeconds(30);
    private readonly UpdateWorkspace _workspace = new(config.WorkRoot);
    private readonly SiteFiles _site = new(config.SiteRoot, config.Preserve);

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);

    internal Action<UpdatePhase>? PhaseWritten { get; init; }

    private string InventoryFile => Path.Combine(_workspace.Root, "installed.json");
    private string BlockedFile => Path.Combine(_workspace.Root, "blocked.json");
    private string BackupOf(Guid job) => Path.Combine(_workspace.Backups, job.ToString("N"));
    private string BackupFiles(Guid job) => Path.Combine(BackupOf(job), "files");
    private string PlanFile(Guid job) => Path.Combine(BackupOf(job), "plan.json");
    private string DatabaseBackupFile(Guid job) => Path.Combine(BackupOf(job), DatabaseBackup.FileName);
    private string PreviousInventoryFile(Guid job) => Path.Combine(BackupOf(job), "installed.json");

    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_workspace.Root);
        FileStream guard;
        try
        {
            guard = new FileStream(_workspace.LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return false;
        }

        using (guard)
        {
            await BeatAsync(ct);
            var open = _workspace.ListJobs().Reverse().Where(j => j.Status is not { IsFinished: true }).ToList();
            var job = open.Find(j => j.Status is { Phase: not UpdatePhase.Queued });
            if (job.Request is null) job = open.Find(j => j.Request.NotBefore <= time.GetUtcNow());
            if (job.Request is null) return false;
            await RunAsync(new Job(_workspace, time, PhaseWritten, job.Request, job.Status), ct);
            return true;
        }
    }

    public async Task<(string? Problem, string? DatabaseProblem)> BeatAsync(CancellationToken ct)
    {
        string? problem = null;
        try
        {
            var probe = Path.Combine(config.SiteRoot, $".gib-update-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            if (!trust.HasKeys) problem = "Güvenilen yayın anahtarı tanımlı değil.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = "Yardımcı uygulama hesabının web köküne yazma yetkisi yok.";
        }

        var databaseProblem = await database.CheckAsync(ct);
        var version = typeof(UpdateEngine).Assembly.GetName().Version!;
        UpdateWorkspace.Write(_workspace.HeartbeatFile, new UpdaterHeartbeat($"{version.Major}.{version.Minor}.{version.Build}", problem is null, problem, time.GetUtcNow(), databaseProblem));
        return (problem, databaseProblem);
    }

    private async Task RunAsync(Job job, CancellationToken ct)
    {
        try
        {
            switch (job.Phase)
            {
                case UpdatePhase.Starting or UpdatePhase.Verifying:
                    log($"{job.Request.Version}: yarım kalan kurulum doğrulanıyor.");
                    await FinishAsync(job, ct);
                    return;
                case UpdatePhase.Stopping or UpdatePhase.UpdatingDatabase or UpdatePhase.Replacing or UpdatePhase.RollingBack:
                    log($"{job.Request.Version}: yarım kalan kurulum geri alınıyor.");
                    await RollBackAsync(job, job.ErrorCode ?? "UPDATE_INTERRUPTED", "Kurulum yarıda kesildi.", ct);
                    return;
            }

            await PrepareAndReplaceAsync(job, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var code = ex is UpdateException known ? known.Code : ex is IOException or UnauthorizedAccessException ? "UPDATE_FILE_ACCESS" : "UPDATE_UNEXPECTED";
            var message = ex is UpdateException ? ex.Message : "Kurulum tamamlanamadı. Ayrıntı yardımcı uygulama günlüğünde.";
            log($"{job.Request.Version}: {code} {ex}");
            if (job.Phase is UpdatePhase.Stopping or UpdatePhase.UpdatingDatabase or UpdatePhase.Replacing or UpdatePhase.Starting or UpdatePhase.Verifying)
            {
                await RollBackAsync(job, code, message, ct);
                return;
            }

            EndMaintenance(job);
            job.Finish(code is "UPDATE_DRAIN_TIMEOUT" or "UPDATE_WINDOW_MISSED" ? UpdatePhase.Postponed : UpdatePhase.Failed, code, message);
        }
    }

    private async Task PrepareAndReplaceAsync(Job job, CancellationToken ct)
    {
        var request = job.Request;
        job.Enter(UpdatePhase.Checking, 5);
        if (request.NotAfter < time.GetUtcNow()) throw new UpdateException("UPDATE_WINDOW_MISSED", "Bakım penceresi kapandı; kurulum ertelendi.");
        var installed = InstalledVersion.Read(config.SiteRoot) ?? throw new UpdateException("UPDATE_SITE_INVALID", "Kurulu sunucu sürümü okunamadı.");
        if (installed.Core != request.FromVersion) throw new UpdateException("UPDATE_SITE_CHANGED", $"Kurulu sürüm istekten sonra değişmiş ({installed.Core}).");
        if (!SemanticVersion.TryParse(request.Version, out var target)) throw new UpdateException("UPDATE_REQUEST_INVALID", "Kurulum isteğindeki sürüm geçersiz.");
        if (request.Automatic && Blocked().Any(b => b.Version == request.Version && b.Commit == request.Commit))
            throw new UpdateException("UPDATE_PREVIOUSLY_FAILED", "Bu paket daha önce açılamadı ve otomatik olarak yeniden denenmez.");
        application.EnsureAvailable(request.Id);
        if (await health.CheckAsync(ct) is not null) throw new UpdateException("UPDATE_SITE_UNHEALTHY", "Kurulu uygulama hazır değil. Önce mevcut sorunu giderin.");

        job.Enter(UpdatePhase.Extracting, 15);
        var (source, files, manifest) = request.Kind == UpdateJobKind.Install
            ? await ExtractAsync(request, installed, ct)
            : FindPrevious(request, target);
        CheckDisk(source);
        var migration = manifest is { RequiresMigration: true } ? await PlanDatabaseAsync(request, manifest, source, ct) : null;

        job.Enter(UpdatePhase.Draining, 35);
        await DrainAsync(job, ct);

        job.Enter(UpdatePhase.Stopping, 55);
        var plan = _site.Plan(files, UpdateWorkspace.Read<InstalledInventory>(InventoryFile));
        var backup = BackupOf(request.Id);
        Directory.CreateDirectory(BackupFiles(request.Id));
        foreach (var name in new[] { "appsettings.json", "web.config" }.Where(n => File.Exists(Path.Combine(config.SiteRoot, n))))
            File.Copy(Path.Combine(config.SiteRoot, name), Path.Combine(backup, name), overwrite: true);
        if (File.Exists(InventoryFile)) File.Copy(InventoryFile, PreviousInventoryFile(request.Id), overwrite: true);
        UpdateWorkspace.Write(PlanFile(request.Id), plan);
        await application.StopAsync(request.Id, ct);
        ForgetInstances();

        if (migration is not null) await UpgradeDatabaseAsync(job, migration, ct);

        job.Enter(UpdatePhase.Replacing, 65);
        _site.Apply(plan, source, BackupFiles(request.Id));
        UpdateWorkspace.Write(InventoryFile, new InstalledInventory(request.Version, request.Commit, request.Id, [.. plan.Replaced, .. plan.Added]));

        job.Enter(UpdatePhase.Starting, 80);
        await FinishAsync(job, ct);
    }

    private sealed record DatabaseMigration(string Script, int Schema, int TargetSchema);

    private async Task<DatabaseMigration?> PlanDatabaseAsync(UpdateJobRequest request, UpdateManifest manifest, string source, CancellationToken ct)
    {
        var file = Path.Combine(source, DatabaseScript.FileName);
        if (DatabaseScript.IsApplied(config.SiteRoot, await File.ReadAllBytesAsync(file, ct), request.CurrentSchema, manifest.MaxSchema)) return null;
        if (request.Automatic) throw new UpdateException("UPDATE_MIGRATION_REQUIRED", "Bu sürüm veritabanını da güncelliyor; yönetici onayı olmadan kurulmaz.");
        if (await database.CheckAsync(ct) is { } problem) throw new UpdateException("UPDATE_DATABASE_ACCESS", problem);
        var current = await database.IdentifyAsync(ct);
        if (request.DatabaseKey is null || current.Key != request.DatabaseKey)
            throw new UpdateException("UPDATE_DATABASE_ACCESS", "Güncelleme hesabının bağlandığı veritabanı, uygulamanın kullandığı veritabanı değil. updater.json içindeki databaseConnection değerini düzeltin.");
        if (current.Schema != request.CurrentSchema) throw new UpdateException("UPDATE_SITE_CHANGED", $"Veritabanı şeması istekten sonra değişmiş ({current.Schema}).");
        return new DatabaseMigration(await File.ReadAllTextAsync(file, ct), current.Schema, manifest.MaxSchema);
    }

    private async Task UpgradeDatabaseAsync(Job job, DatabaseMigration migration, CancellationToken ct)
    {
        var request = job.Request;
        job.Enter(UpdatePhase.UpdatingDatabase, 58);
        var backup = await database.BackupAsync($"GIBFramework-{request.FromVersion}-{request.Id:N}.bak", ct);
        UpdateWorkspace.Write(DatabaseBackupFile(request.Id), new DatabaseBackup(backup, migration.Schema, migration.TargetSchema, time.GetUtcNow()));
        log($"{request.Version}: veritabanı yedeği alındı: {backup}");
        await database.ApplyAsync(migration.Script, ct);
        var updated = await database.IdentifyAsync(ct);
        if (updated.Schema != migration.TargetSchema)
            throw new UpdateException("UPDATE_DATABASE_FAILED", $"Veritabanı güncellemesinden sonra şema {migration.TargetSchema} bekleniyordu, {updated.Schema} bulundu.");
        log($"{request.Version}: veritabanı şeması {migration.Schema} → {updated.Schema}.");
    }

    private string BackupNote(Guid job) => UpdateWorkspace.Read<DatabaseBackup>(DatabaseBackupFile(job)) is { } backup ? $" Veritabanı yedeği: {backup.File}." : string.Empty;

    private async Task<(string Source, IReadOnlyList<string> Files, UpdateManifest? Manifest)> ExtractAsync(UpdateJobRequest request, SemanticVersion installed, CancellationToken ct)
    {
        var package = _workspace.PackageDirectory(request.Tag);
        byte[] manifestBytes, signature;
        try
        {
            manifestBytes = await File.ReadAllBytesAsync(Path.Combine(package, UpdateManifest.FileName), ct);
            signature = await File.ReadAllBytesAsync(Path.Combine(package, UpdateManifest.SignatureFileName), ct);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new UpdateException("UPDATE_PACKAGE_MISSING", "İndirilmiş paket bulunamadı. Paketi yeniden indirin.", ex);
        }

        var manifest = UpdateVerifier.Verify(manifestBytes, signature, trust, new ReleaseExpectation(request.Tag, request.Commit, installed, request.CurrentSchema));
        if (manifest.Version != request.Version) throw new UpdateException("UPDATE_MANIFEST_MISMATCH", "Paket sürümü kurulum isteğiyle uyuşmuyor.");
        var destination = Path.Combine(_workspace.Versions, $"{manifest.Version}-{manifest.Sha256[..12]}-{request.Id:N}");
        if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
        return (destination, await PackageArchive.ExtractAsync(Path.Combine(package, manifest.Asset), manifest, destination, ct), manifest);
    }

    private (string Source, IReadOnlyList<string> Files, UpdateManifest? Manifest) FindPrevious(UpdateJobRequest request, SemanticVersion target)
    {
        var last = _workspace.ListJobs().Where(j => j.Status is { Phase: UpdatePhase.Succeeded }).Select(j => j.Request).FirstOrDefault()
            ?? throw new UpdateException("UPDATE_NO_PREVIOUS", "Geri dönülecek önceki kurulum yok.");
        if (last.FromVersion != request.Version || last.CurrentSchema != request.CurrentSchema)
            throw new UpdateException("UPDATE_ROLLBACK_INCOMPATIBLE", "Önceki kurulum bu veritabanı şemasıyla kullanılamaz.");
        var source = BackupFiles(last.Id);
        if (!Directory.Exists(source) || InstalledVersion.Read(source)?.Core != target.Core) throw new UpdateException("UPDATE_NO_PREVIOUS", "Önceki kurulumun dosyaları bulunamadı.");
        return (source, SiteFiles.List(source), null);
    }

    private void CheckDisk(string source)
    {
        var needed = new DirectoryInfo(source).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) * 2;
        foreach (var root in new[] { config.SiteRoot, config.WorkRoot })
        {
            if (new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace < needed)
                throw new UpdateException("UPDATE_DISK_SPACE", $"Kurulum için en az {needed / 1024 / 1024} MB boş disk alanı gerekiyor.");
        }
    }

    private async Task DrainAsync(Job job, CancellationToken ct)
    {
        if (UpdateWorkspace.Read<MaintenanceMarker>(_workspace.MaintenanceFile) is { } marker && marker.JobId != job.Request.Id)
            throw new UpdateException("UPDATE_FOREIGN_MAINTENANCE", "Başka bir işlemin bakım işareti var. Kurulum başlatılmadı.");
        var started = time.GetUtcNow();
        UpdateWorkspace.Write(_workspace.MaintenanceFile, new MaintenanceMarker(job.Request.Id, started));
        var deadline = started + TimeSpan.FromMinutes(config.DrainTimeoutMinutes);
        if (job.Request.NotAfter is { } end && end < deadline) deadline = end;
        while (true)
        {
            var live = _workspace.ReadInstances().Where(i => time.GetUtcNow() - i.UpdatedAt < InstanceFreshness).ToList();
            if (live.Count > 0 && live.All(i => i.DrainingJob == job.Request.Id && i.Idle)) return;
            if (time.GetUtcNow() >= deadline)
                throw new UpdateException("UPDATE_DRAIN_TIMEOUT", "Süren işlemler zamanında bitmedi; kurulum ertelendi. " + (live.Select(i => i.BusyReason).FirstOrDefault(r => r is not null) ?? "Uygulamadan durum alınamadı."));
            await Task.Delay(PollInterval, time, ct);
        }
    }

    private async Task FinishAsync(Job job, CancellationToken ct)
    {
        var problem = await StartAndVerifyAsync(job, job.Request.Version, UpdatePhase.Verifying, ct);
        if (problem is not null)
        {
            await RollBackAsync(job, problem, "Yeni sürüm doğrulanamadı.", ct);
            return;
        }

        if (job.Request.Kind == UpdateJobKind.Rollback && UpdateWorkspace.Read<InstalledInventory>(PreviousInventoryFile(job.Request.Id)) is { } left)
            Block(left.Version, left.Commit, "UPDATE_ROLLED_BACK");
        EndMaintenance(job);
        job.Finish(UpdatePhase.Succeeded, null, null);
        log($"{job.Request.Version}: kurulum tamamlandı.");
        Prune(job.Request.Id);
    }

    private async Task<string?> StartAndVerifyAsync(Job job, string version, UpdatePhase phase, CancellationToken ct)
    {
        var restarted = time.GetUtcNow();
        await application.StartAsync(job.Request.Id, ct);
        job.Enter(phase, phase == UpdatePhase.Verifying ? 90 : 95);
        if (InstalledVersion.Read(config.SiteRoot)?.Core != version) return "UPDATE_WRONG_VERSION";
        var deadline = restarted + TimeSpan.FromSeconds(config.StartTimeoutSeconds);
        while (true)
        {
            var problem = await health.CheckAsync(ct);
            if (problem is null)
            {
                var live = _workspace.ReadInstances().Where(i => time.GetUtcNow() - i.UpdatedAt < InstanceFreshness).ToList();
                if (live.Count > 0 && live.All(i => i.Version == version && i.PanelVersion == InstalledVersion.ReadPanel(config.SiteRoot))) return null;
                problem = "UPDATE_WRONG_VERSION";
            }

            if (time.GetUtcNow() >= deadline) return problem;
            await Task.Delay(PollInterval, time, ct);
        }
    }

    private async Task RollBackAsync(Job job, string code, string message, CancellationToken ct)
    {
        var id = job.Request.Id;
        try
        {
            job.Enter(UpdatePhase.RollingBack, 92, code, message);
            if (job.Reached(UpdatePhase.Replacing) && UpdateWorkspace.Read<ReplacementPlan>(PlanFile(id)) is { } plan)
            {
                await application.StopAsync(id, ct);
                ForgetInstances();
                _site.Restore(plan, BackupFiles(id));
                if (File.Exists(PreviousInventoryFile(id))) File.Copy(PreviousInventoryFile(id), InventoryFile, overwrite: true);
                else File.Delete(InventoryFile);
            }

            if (job.Request.Kind == UpdateJobKind.Install && code is "UPDATE_HEALTH_FAILED" or "UPDATE_NOT_READY" or "UPDATE_WRONG_VERSION") Block(job.Request.Version, job.Request.Commit, code);
            if (await StartAndVerifyAsync(job, job.Request.FromVersion, UpdatePhase.RollingBack, ct) is { } problem)
                throw new UpdateException(problem, "Önceki sürüm geri yüklendi ama hazır olmadı.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Bakım işareti bilerek kaldırılmaz: doğrulanmamış uygulama yeni fatura göndermemelidir.
            log($"{job.Request.Version}: geri alma başarısız. {ex}");
            job.Finish(UpdatePhase.RollbackFailed, "UPDATE_ROLLBACK_FAILED",
                $"{message} Önceki sürüm de doğrulanamadı ({(ex as UpdateException)?.Code ?? ex.GetType().Name}; ilk neden {code}). Yeni işler durduruldu. Yedek: {BackupOf(id)}.{BackupNote(id)} docs/guncelleme.md içindeki kurtarma adımlarını izleyin.");
            return;
        }

        EndMaintenance(job);
        job.Finish(UpdatePhase.RolledBack, code, message + " Önceki sürüm geri yüklendi ve doğrulandı." + BackupNote(id));
        log($"{job.Request.Version}: {code}; önceki sürüm geri yüklendi.");
    }

    private void EndMaintenance(Job job)
    {
        if (UpdateWorkspace.Read<MaintenanceMarker>(_workspace.MaintenanceFile)?.JobId == job.Request.Id) File.Delete(_workspace.MaintenanceFile);
    }

    private void ForgetInstances()
    {
        if (!Directory.Exists(_workspace.Instances)) return;
        foreach (var file in Directory.EnumerateFiles(_workspace.Instances)) File.Delete(file);
    }

    private void Block(string version, string commit, string code) =>
        UpdateWorkspace.Write(BlockedFile, Blocked().Append(new BlockedPackage(version, commit, code, time.GetUtcNow())).TakeLast(50).ToArray());

    private BlockedPackage[] Blocked() => UpdateWorkspace.Read<BlockedPackage[]>(BlockedFile) ?? [];

    private void Prune(Guid current)
    {
        try
        {
            if (Directory.Exists(_workspace.Versions))
                foreach (var directory in Directory.EnumerateDirectories(_workspace.Versions)) Directory.Delete(directory, recursive: true);
            var keep = _workspace.ListJobs().Where(j => j.Status is { Phase: UpdatePhase.Succeeded or UpdatePhase.RollbackFailed }).Take(2).Select(j => j.Request.Id).Append(current).ToHashSet();
            foreach (var directory in Directory.EnumerateDirectories(_workspace.Backups))
                if (Guid.TryParseExact(Path.GetFileName(directory), "N", out var id) && !keep.Contains(id)) Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log("Eski kurulum dosyaları temizlenemedi: " + ex.Message);
        }
    }

    private sealed class Job(UpdateWorkspace workspace, TimeProvider clock, Action<UpdatePhase>? written, UpdateJobRequest request, UpdateJobStatus? status)
    {
        private UpdateJobStatus? _status = status;

        public UpdateJobRequest Request { get; } = request;
        public UpdatePhase Phase => _status?.Phase ?? UpdatePhase.Queued;
        public string? ErrorCode => _status?.ErrorCode;
        public bool Reached(UpdatePhase phase) => _status?.History.Any(h => h.Phase == phase) == true;

        public void Enter(UpdatePhase phase, int progress, string? code = null, string? message = null)
        {
            var now = clock.GetUtcNow();
            var history = _status?.History ?? [new UpdatePhaseEntry(UpdatePhase.Queued, Request.RequestedAt)];
            _status = new UpdateJobStatus(Request.Id, phase, progress, code ?? _status?.ErrorCode, message ?? _status?.Message,
                history[^1].Phase == phase ? history : [.. history, new UpdatePhaseEntry(phase, now)], now);
            UpdateWorkspace.Write(workspace.StatusFile(Request.Id), _status);
            written?.Invoke(phase);
        }

        public void Finish(UpdatePhase phase, string? code, string? message) => Enter(phase, 100, code, message);
    }
}
