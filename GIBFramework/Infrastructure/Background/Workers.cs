using GIBFramework.DAL;
using GIBFramework.DAL.Invoices;
using GIBFramework.DAL.LegalSources;
using GIBFramework.Infrastructure.Tenancy;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Invoices;
using GIBFramework.Services.TaxOffices;

namespace GIBFramework.Infrastructure.Background;

public sealed class WorkerWakeup : IDisposable
{
    public SemaphoreSlim Dispatcher { get; } = new(0, 1);
    public SemaphoreSlim Messaging { get; } = new(0, 1);
    public SemaphoreSlim Signing { get; } = new(0, 1);

    public void PulseDispatcher() => Pulse(Dispatcher);

    public void PulseMessaging() => Pulse(Messaging);

    public void PulseSigning() => Pulse(Signing);

    private static void Pulse(SemaphoreSlim signal)
    {
        if (signal.CurrentCount == 0)
        {
            try
            {
                signal.Release();
            }
            catch (SemaphoreFullException)
            {
            }
        }
    }

    public void Dispose()
    {
        Dispatcher.Dispose();
        Messaging.Dispose();
        Signing.Dispose();
    }
}

public abstract partial class PeriodicWorker(IServiceScopeFactory scopes, ILogger logger) : BackgroundService
{
    protected abstract TimeSpan Interval { get; }

    protected virtual SemaphoreSlim? WakeupSignal => null;

    protected abstract Task RunOnceAsync(IServiceProvider services, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using (var startup = scopes.CreateAsyncScope())
        {
            var database = startup.ServiceProvider.GetRequiredService<DatabaseInitialization>();
            if (!database.Configured) return;
            await database.WaitAsync(stoppingToken);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                using var lease = scope.ServiceProvider.GetRequiredService<MaintenanceGate>().TryEnter();
                if (lease is null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }

                scope.ServiceProvider.GetRequiredService<RequestTenantContext>().UseSystem();
                await RunOnceAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                Log.Failed(logger, GetType().Name, ex);
            }

            if (WakeupSignal is { } signal)
            {
                await signal.WaitAsync(Interval, stoppingToken);
            }
            else
            {
                await Task.Delay(Interval, stoppingToken);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "{Worker} turu başarısız.")]
        public static partial void Failed(ILogger logger, string worker, Exception exception);
    }
}

public sealed partial class DispatcherWorker(IServiceScopeFactory scopes, WorkerOptions options, WorkerWakeup wakeup, IClock clock, ILogger<DispatcherWorker> logger)
    : PeriodicWorker(scopes, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(Math.Max(1, options.DispatcherIntervalSeconds));

    protected override SemaphoreSlim? WakeupSignal => wakeup.Dispatcher;

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        var connections = services.GetRequiredService<SqlConnectionFactory>();
        var invoices = services.GetRequiredService<IInvoiceRepository>();
        var service = services.GetRequiredService<InvoiceService>();
        var maintenance = services.GetRequiredService<MaintenanceGate>();
        var before = clock.UtcNow;
        (DateTimeOffset UpdatedAt, Guid Id)? after = null;
        while (true)
        {
            IReadOnlyList<(Guid TenantId, Guid Id, DateTimeOffset UpdatedAt)> batch;
            await using (var conn = await connections.OpenSystemAsync(ct))
            {
                batch = await invoices.FindByStatusAsync(conn, [DocumentStatus.Queued], before, 20, ct, after);
            }

            foreach (var (tenantId, id, _) in batch)
            {
                if (maintenance.IsClosed) return;
                try
                {
                    await service.TransmitAsync(tenantId, id, Actor.System, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    Log.ItemFailed(logger, id, ex);
                }
            }

            if (batch.Count < 20) return;
            after = (batch[^1].UpdatedAt, batch[^1].Id);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Fatura gönderim kuyruğu işlenemedi: {InvoiceId}")]
        public static partial void ItemFailed(ILogger logger, Guid invoiceId, Exception exception);
    }
}

public sealed class SigningWorker(IServiceScopeFactory scopes, SigningOptions options, WorkerWakeup wakeup, ILogger<SigningWorker> logger) : PeriodicWorker(scopes, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(Math.Max(5, options.QueueIntervalSeconds));

    protected override SemaphoreSlim? WakeupSignal => wakeup.Signing;

    protected override Task RunOnceAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<Services.Signing.SigningQueueService>().RunAsync(ct);
}

public sealed partial class ReconciliationWorker(IServiceScopeFactory scopes, WorkerOptions options, IClock clock, ILogger<ReconciliationWorker> logger)
    : PeriodicWorker(scopes, logger)
{
    private const int BatchSize = 50;

    private (DateTimeOffset UpdatedAt, Guid Id)? _after;

    protected override TimeSpan Interval => TimeSpan.FromMinutes(Math.Max(1, options.ReconciliationIntervalMinutes));

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        var connections = services.GetRequiredService<SqlConnectionFactory>();
        var invoices = services.GetRequiredService<IInvoiceRepository>();
        IReadOnlyList<(Guid TenantId, Guid Id, DateTimeOffset UpdatedAt)> batch;
        await using (var conn = await connections.OpenSystemAsync(ct))
        {
            batch = await invoices.FindByStatusAsync(
                conn,
                [DocumentStatus.Transmitting, DocumentStatus.InDoubt, DocumentStatus.Sent, DocumentStatus.Acknowledged],
                clock.UtcNow.AddMinutes(-1),
                BatchSize,
                ct,
                _after);
        }

        _after = batch.Count < BatchSize ? null : (batch[^1].UpdatedAt, batch[^1].Id);

        var service = services.GetRequiredService<InvoiceService>();
        var maintenance = services.GetRequiredService<MaintenanceGate>();
        foreach (var (tenantId, id, _) in batch)
        {
            if (maintenance.IsClosed) return;
            try
            {
                await service.RefreshStatusAsync(tenantId, id, Actor.System, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Log.ItemFailed(logger, id, ex);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Fatura mutabakat kontrolü başarısız: {InvoiceId}")]
        public static partial void ItemFailed(ILogger logger, Guid invoiceId, Exception exception);
    }
}

public sealed partial class LegalSourceWatcher(
    IServiceScopeFactory scopes,
    WorkerOptions options,
    IHttpClientFactory http,
    RuleSet rules,
    IClock clock,
    ILogger<LegalSourceWatcher> logger) : PeriodicWorker(scopes, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromHours(Math.Max(1, options.LegalSourceWatcherIntervalHours));

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        var checks = services.GetRequiredService<ILegalSourceCheckRepository>();
        var audit = services.GetRequiredService<IAuditTrail>();
        using var client = http.CreateClient(nameof(LegalSourceWatcher));

        foreach (var source in rules.Sources.Where(s => s.Uri is not null))
        {
            var previous = await checks.GetLastHashAsync(source.Code, ct) ?? source.Sha256;
            try
            {
                if (source.Uri is not { IsAbsoluteUri: true } uri || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0)
                    throw new HttpRequestException("Mevzuat kaynağı HTTPS adresi gerektirir.");
                using var response = await client.GetAsync(uri, ct);
                var bytes = response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
                var hash = bytes is null ? null : Hashing.Sha256Hex(bytes);
                var changed = hash is not null && previous is not null && !string.Equals(hash, previous, StringComparison.OrdinalIgnoreCase);
                await checks.InsertAsync(new LegalSourceCheck(0, source.Code, source.Uri!.ToString(), clock.UtcNow, (int)response.StatusCode, hash, previous, changed, null), ct);

                if (changed)
                {
                    Log.Changed(logger, source.Code, previous!, hash!);
                    await audit.AppendSystemAsync(TaxOfficeImportService.PlatformTenantId,
                        new AuditEntry("LEGAL_SOURCE_CHANGED", "LegalSource", source.Code, "Success", new { previous, current = hash, source.Uri }), null, ct);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                await checks.InsertAsync(new LegalSourceCheck(0, source.Code, source.Uri!.ToString(), clock.UtcNow, null, null, previous, false, ex.Message), ct);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "LEGAL SOURCE CHANGED: {Source} (önceki: {Previous}, yeni: {Current}). Kural incelemesi gerekli.")]
        public static partial void Changed(ILogger logger, string source, string previous, string current);
    }
}

public sealed partial class CertificateExpiryMonitor(
    IServiceScopeFactory scopes,
    ISigningCertificateProvider certificates,
    SigningOptions options,
    IClock clock,
    ILogger<CertificateExpiryMonitor> logger) : PeriodicWorker(scopes, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromHours(12);

    public static int DaysLeft(DateTime notAfter, DateTimeOffset now) => (int)Math.Floor((notAfter.ToUniversalTime() - now.UtcDateTime).TotalDays);

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        await services.GetRequiredService<Services.Signing.SigningDeviceService>().NotifyExpiringAsync(ct);
        if (options.Mode == SigningMode.WindowsStore && string.IsNullOrWhiteSpace(options.Thumbprint)) return;
        using var cert = certificates.GetSigningCertificate();
        var days = DaysLeft(cert.NotAfter, clock.UtcNow);
        var threshold = options.ExpiryAlertDays.Where(d => days <= d).DefaultIfEmpty(-1).Min();
        if (days < 0)
        {
            Log.Expired(logger, cert.Subject, cert.NotAfter);
        }
        else if (threshold >= 0)
        {
            Log.Expiring(logger, cert.Subject, days, threshold);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Critical, Message = "İmza sertifikasının süresi DOLDU: {Subject} ({NotAfter}). Belge imzalanamaz.")]
        public static partial void Expired(ILogger logger, string subject, DateTime notAfter);

        [LoggerMessage(Level = LogLevel.Warning, Message = "İmza sertifikası {Days} gün içinde dolacak ({Threshold} gün eşiği): {Subject}")]
        public static partial void Expiring(ILogger logger, string subject, int days, int threshold);
    }
}
