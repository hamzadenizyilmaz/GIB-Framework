using GIBFramework.DAL;
using GIBFramework.DAL.EArchive;
using GIBFramework.Services.EArchive;
using GIBFramework.Services.Invoices;

namespace GIBFramework.Infrastructure.Background;

public sealed partial class EArchiveReportWorker(IServiceScopeFactory scopes, IClock clock, ILogger<EArchiveReportWorker> logger) : PeriodicWorker(scopes, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(10);

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        var connections = services.GetRequiredService<SqlConnectionFactory>();
        var repository = services.GetRequiredService<EArchiveReportRepository>();
        var service = services.GetRequiredService<EArchiveReportService>();
        var maintenance = services.GetRequiredService<MaintenanceGate>();

        IReadOnlyList<Guid> tenants;
        await using (var conn = await connections.OpenSystemAsync(ct)) tenants = await repository.TenantsAsync(conn, ct);
        foreach (var tenantId in tenants)
        {
            if (maintenance.IsClosed) return;
            await GuardAsync(tenantId, () => service.CreateDueAsync(tenantId, ct), ct);
        }

        IReadOnlyList<(Guid TenantId, Guid Id)> due;
        await using (var conn = await connections.OpenSystemAsync(ct)) due = await repository.DueAsync(conn, clock.UtcNow, ct);
        foreach (var (tenantId, id) in due)
        {
            if (maintenance.IsClosed) return;
            await GuardAsync(tenantId, () => service.AdvanceAsync(tenantId, id, Actor.System, ct), ct);
        }
    }

    private async Task GuardAsync(Guid tenantId, Func<Task> work, CancellationToken ct)
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Failed(logger, tenantId, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "e-Arşiv raporu işlenemedi. Firma: {TenantId}")]
        public static partial void Failed(ILogger logger, Guid tenantId, Exception exception);
    }
}
