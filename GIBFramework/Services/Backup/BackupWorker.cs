using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GIBFramework.Services.Backup;

public sealed class BackupWorker(
    IServiceScopeFactory scopeFactory,
    IClock clock,
    Infrastructure.Background.MaintenanceGate maintenance,
    ILogger<BackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {

        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var lease = maintenance.TryEnter();
                if (lease is not null) await CheckAndRunDueBackupsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Otomatik yedekleme kontrolü sırasında hata oluştu.");
            }

            await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken);
        }
    }

    private async Task CheckAndRunDueBackupsAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var backups = scope.ServiceProvider.GetRequiredService<BackupService>();
        var configs = await backups.ListConfigsAsync(ct);
        var now = clock.UtcNow;

        foreach (var cfg in configs.Where(c => c.IsEnabled && !string.IsNullOrWhiteSpace(c.ScheduleCron)))
        {
            var interval = ParseScheduleInterval(cfg.ScheduleCron!);
            if (interval is null) continue;

            if (cfg.LastRunAt is { } last && (now - last) < interval.Value)
                continue;

            logger.LogInformation("Zamanlanmış yedekleme başlatılıyor: {Name} ({Provider})", cfg.Name, cfg.Provider);
            await backups.ExecuteBackupAsync(new RunBackupRequest(cfg.Id, "Full", null), "system-scheduler", "Scheduled", ct);
        }
    }

    internal static TimeSpan? ParseScheduleInterval(string cronOrKeyword)
    {
        var raw = cronOrKeyword.Trim().ToLowerInvariant();
        if (raw is "hourly" or "@hourly" or "saatlik" or "0 * * * *") return TimeSpan.FromHours(1);
        if (raw is "6h" or "0 */6 * * *") return TimeSpan.FromHours(6);
        if (raw is "12h" or "0 */12 * * *") return TimeSpan.FromHours(12);
        if (raw is "daily" or "@daily" or "günlük" or "gunluk" or "0 0 * * *") return TimeSpan.FromHours(24);
        if (raw is "weekly" or "@weekly" or "haftalık" or "haftalik" or "0 0 * * 1") return TimeSpan.FromDays(7);
        if (raw is "monthly" or "@monthly" or "aylık" or "aylik") return TimeSpan.FromDays(30);

        return null;
    }
}
