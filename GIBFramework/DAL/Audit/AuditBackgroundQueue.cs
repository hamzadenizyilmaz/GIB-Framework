using System.Threading.Channels;
using GIBFramework.Infrastructure.Tenancy;
using GIBFramework.Models.Audit;

namespace GIBFramework.DAL.Audit;

public sealed record QueuedAuditItem(
    Guid TenantId,
    string? UserId,
    ActorType ActorType,
    string? Ip,
    string? UserAgent,
    string? CorrelationId,
    string? TraceId,
    IReadOnlyList<string> Roles,
    AuditEntry Entry,
    DateTimeOffset TimestampUtc);

public sealed partial class AuditBackgroundQueue(IServiceScopeFactory scopes, DatabaseInitialization database, ILogger<AuditBackgroundQueue> logger) : BackgroundService
{
    private readonly Channel<QueuedAuditItem> channel = Channel.CreateBounded<QueuedAuditItem>(
        new BoundedChannelOptions(4096) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest },
        dropped => Log.Dropped(logger, dropped.Entry.Action, dropped.CorrelationId));

    public bool TryEnqueue(QueuedAuditItem item) => channel.Writer.TryWrite(item);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!database.Configured)
        {
            return;
        }

        await database.WaitAsync(stoppingToken);
        await foreach (var item in channel.Reader.ReadAllAsync(stoppingToken))
        {
            await PersistAsync(item, stoppingToken);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        channel.Writer.TryComplete();
        await base.StopAsync(cancellationToken);
        while (channel.Reader.TryRead(out var remaining))
        {
            await PersistAsync(remaining, cancellationToken);
        }
    }

    private async Task PersistAsync(QueuedAuditItem item, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<RequestTenantContext>().UseSystem();
            var trail = scope.ServiceProvider.GetRequiredService<SqlAuditTrail>();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            await trail.AppendQueuedAsync(
                item.TenantId,
                item.UserId,
                item.ActorType,
                item.Ip,
                item.UserAgent,
                item.CorrelationId,
                item.TraceId,
                item.Roles,
                item.Entry,
                item.TimestampUtc,
                deadline.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.PersistFailed(logger, item.Entry.Action, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Denetim kuyruğu dolu; kayıt düşürüldü: {Action} ({CorrelationId})")]
        public static partial void Dropped(ILogger logger, string action, string? correlationId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Arka plan denetim kaydı yazılamadı: {Action}")]
        public static partial void PersistFailed(ILogger logger, string action, Exception exception);
    }
}
