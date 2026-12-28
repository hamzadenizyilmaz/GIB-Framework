using GIBFramework.Services.Updates;

namespace GIBFramework.Infrastructure.Background;

public sealed class UpdateCheckWorker(UpdateService updates, UpdateEnvironment environment, MaintenanceGate gate, IClock clock, ILogger<UpdateCheckWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    private readonly TimeSpan _jitter = TimeSpan.FromMinutes(Random.Shared.NextDouble() * 20);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (environment.Workspace is null) return;
        await updates.WakeSignal.WaitAsync(TimeSpan.FromSeconds(Random.Shared.Next(20, 60)), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (IsDue(updates.Policy, updates.State, clock.UtcNow, _jitter)) await updates.CheckAsync();
                if (!gate.IsClosed) await updates.RunAutomaticAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Güncelleme turu tamamlanamadı ({ErrorType}): {Reason}", ex.GetType().Name, ex.Message);
            }

            await updates.WakeSignal.WaitAsync(Tick, stoppingToken);
        }
    }

    internal static bool IsDue(UpdatePolicy policy, UpdateCheckState state, DateTimeOffset now, TimeSpan jitter) =>
        policy.Mode != UpdateMode.Off
        && !(state.RetryAt > now)
        && (state.LastAttemptAt is not { } last || state.Channel != policy.Channel || now - last >= TimeSpan.FromHours(policy.CheckIntervalHours) + jitter
            || (state.ErrorCode is not null && now - last >= TimeSpan.FromHours(1) + jitter));
}
