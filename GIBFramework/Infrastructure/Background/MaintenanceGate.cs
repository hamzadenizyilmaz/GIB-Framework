using System.Collections.Concurrent;
using GIBFramework.Services.Updates;

namespace GIBFramework.Infrastructure.Background;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowDuringMaintenanceAttribute : Attribute;

public sealed class MaintenanceGate(IClock clock)
{
    private readonly object _sync = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _holds = new(StringComparer.Ordinal);
    private Guid? _job;
    private int _active;

    public Guid? DrainingJob
    {
        get { lock (_sync) return _job; }
    }

    public bool IsClosed => DrainingJob is not null;

    public void Set(Guid? job)
    {
        lock (_sync) _job = job;
    }

    public IDisposable? TryEnter(bool allowDuringMaintenance = false)
    {
        lock (_sync)
        {
            if (_job is not null && !allowDuringMaintenance) return null;
            _active++;
            return new Lease(this);
        }
    }

    public void Hold(string key, TimeSpan lifetime) => _holds[key] = clock.UtcNow + lifetime;

    public void Release(string key) => _holds.TryRemove(key, out _);

    public string? BusyReason
    {
        get
        {
            lock (_sync)
            {
                if (_active > 0) return $"{_active} işlem sürüyor.";
            }

            foreach (var (key, until) in _holds)
                if (until <= clock.UtcNow) _holds.TryRemove(key, out _);
            return _holds.IsEmpty ? null : $"{_holds.Count} imza veya SMS onayı bekleniyor.";
        }
    }

    private void Leave()
    {
        lock (_sync) _active--;
    }

    private sealed class Lease(MaintenanceGate gate) : IDisposable
    {
        private MaintenanceGate? _gate = gate;

        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Leave();
    }
}

public sealed class InstanceReporter(MaintenanceGate gate, UpdateEnvironment environment, IServiceScopeFactory scopes, IClock clock, ILogger<InstanceReporter> logger) : BackgroundService
{
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(5);
    private readonly Guid _id = Guid.NewGuid();
    private readonly DateTimeOffset _started = clock.UtcNow;

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        ReadMarker();
        await base.StartAsync(cancellationToken);
    }

    private void ReadMarker()
    {
        if (environment.Workspace is { } workspace && Directory.Exists(workspace.Root))
            gate.Set(File.Exists(workspace.MaintenanceFile) ? UpdateWorkspace.Read<MaintenanceMarker>(workspace.MaintenanceFile)?.JobId ?? Guid.Empty : null);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (environment.Workspace is not { } workspace) return;
        var file = Path.Combine(workspace.Instances, _id.ToString("N") + ".json");
        var written = DateTimeOffset.MinValue;
        InstanceState? last = null;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    ReadMarker();
                    if (Directory.Exists(workspace.Root))
                    {
                        var job = gate.DrainingJob;
                        var busy = job is null ? null : gate.BusyReason ?? await DatabaseWorkAsync(stoppingToken);
                        var state = new InstanceState(_id, environment.InstalledVersion.Core, environment.PanelVersion, _started, clock.UtcNow, job, job is not null && busy is null, busy);
                        if (last is null || state with { UpdatedAt = last.UpdatedAt } != last || clock.UtcNow - written >= Heartbeat)
                        {
                            UpdateWorkspace.Write(file, state);
                            (last, written) = (state, clock.UtcNow);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning("Güncelleme dizinine durum yazılamadı: {Reason}", ex.Message);
                    await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                }

                await Task.Delay(gate.IsClosed ? TimeSpan.FromMilliseconds(500) : TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    private async Task<string?> DatabaseWorkAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (!scope.ServiceProvider.GetRequiredService<DAL.DatabaseInitialization>().Ready) return null;
        try
        {
            await using var conn = await scope.ServiceProvider.GetRequiredService<DAL.SqlConnectionFactory>().OpenSystemAsync(ct);
            await using var cmd = Base.Extensions.SqlExtensions.Command(conn, """
                SELECT CASE
                    WHEN EXISTS (SELECT 1 FROM dbo.Invoices WHERE Status = 'Transmitting' AND UpdatedAt > @recent) THEN N'Fatura gönderimi sürüyor.'
                    WHEN EXISTS (SELECT 1 FROM dbo.EArchiveReports WHERE Status = 'Sending' AND UpdatedAt > @recent) THEN N'e-Arşiv raporu gönderiliyor.'
                    WHEN EXISTS (SELECT 1 FROM dbo.OutboxEvents WHERE ProcessedAt IS NULL AND LeaseUntil > @now) THEN N'Bildirim kuyruğu işleniyor.'
                END;
                """);
            cmd.Parameters.AddWithValue("@recent", clock.UtcNow.AddMinutes(-3));
            cmd.Parameters.AddWithValue("@now", clock.UtcNow);
            return await cmd.ExecuteScalarAsync(ct) as string;
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            return "Veritabanındaki işlerin durumu okunamadı.";
        }
    }
}
