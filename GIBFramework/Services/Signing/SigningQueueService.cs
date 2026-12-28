using System.Security.Cryptography;
using GIBFramework.DAL;
using GIBFramework.DAL.Signing;
using GIBFramework.Infrastructure.Background;
using GIBFramework.Infrastructure.Tenancy;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Signing;
using GIBFramework.Services.Invoices;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Services.Signing;

public sealed record BulkSignItem(Guid InvoiceId, bool Signed, string? DocumentNumber, string? Code, string? Message);

public sealed partial class SigningQueueService(
    SigningRepository repository,
    SigningPolicyService policies,
    IServiceScopeFactory scopes,
    MaintenanceGate maintenance,
    IAuditTrail audit,
    IClock clock,
    ILogger<SigningQueueService> logger)
{
    public const int MaxBulk = 100;
    public const int MaxAttempts = 8;

    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Abandoned = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)];

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await repository.EnqueueApprovedAsync(clock.UtcNow, ct);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            Log.EnqueueRace(logger, ex);
        }

        foreach (var policy in await repository.KeyPoliciesAsync(ct))
        {
            if (maintenance.IsClosed) return;
            if (policy is { Method: SigningMethod.Server, Key: { } key }) await RunTenantAsync(policy.TenantId, key, ct);
        }
    }

    private async Task RunTenantAsync(Guid tenantId, SigningKeyReference key, CancellationToken ct)
    {
        if (!await repository.HasDueAsync(tenantId, clock.UtcNow, ct)) return;
        var inspection = await policies.InspectAsync(tenantId, key, ct);
        if (!inspection.Ready)
        {
            if (await repository.BlockAsync(tenantId, inspection.Code!, inspection.Message!, clock.UtcNow, ct) > 0) Log.KeyBlocked(logger, tenantId, inspection.Code!, inspection.Message!);
            return;
        }

        while (!maintenance.IsClosed && await repository.ClaimAsync(tenantId, clock.UtcNow, Lease, Abandoned, ct) is { } job)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<RequestTenantContext>().UseSystem(tenantId);
                await scope.ServiceProvider.GetRequiredService<InvoiceService>().SignAsync(job.InvoiceId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                var transient = ex is ProviderUnavailableException or SqlException or CryptographicException or TimeoutException or OperationCanceledException or IOException or ConflictException { Code: "OPERATION_IN_PROGRESS" or "INVOICE_CONCURRENCY" };
                var retry = transient && job.Attempts < MaxAttempts;
                var (code, message) = SigningPolicyService.Describe(ex);
                await repository.ReleaseAsync(tenantId, job, retry ? SigningJobStatus.Waiting : SigningJobStatus.Failed,
                    retry ? clock.UtcNow + Backoff[Math.Min(job.Attempts - 1, Backoff.Length - 1)] : null, code, message, clock.UtcNow, CancellationToken.None);
                Log.JobFailed(logger, job.InvoiceId, code, ex);
                if (ex is ProviderUnavailableException or CryptographicException) return;
            }
        }
    }

    public async Task<IReadOnlyList<BulkSignItem>> SignManyAsync(Guid tenantId, IReadOnlyList<Guid> invoiceIds, InvoiceService invoices, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoiceIds);
        ArgumentNullException.ThrowIfNull(invoices);
        var ids = invoiceIds.Distinct().ToArray();
        if (ids.Length is 0 or > MaxBulk) throw new ValidationFailedException("SIGN_BULK_SIZE", $"Bir seferde 1 ile {MaxBulk} arasında fatura imzalanabilir.", []);
        var results = new List<BulkSignItem>(ids.Length);
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var signed = await invoices.SignAsync(id, ct);
                results.Add(new BulkSignItem(id, true, signed.DocumentNumber, null, null));
            }
            catch (Exception ex) when (ex is DomainException or ValidationFailedException or ForbiddenOperationException or ConflictException or NotFoundException or ProviderUnavailableException or CryptographicException)
            {
                var (code, message) = ex is NotFoundException ? ("NOT_FOUND", ex.Message) : SigningPolicyService.Describe(ex);
                results.Add(new BulkSignItem(id, false, null, code, message));
                if (ex is ProviderUnavailableException or CryptographicException) break;
            }
        }

        await audit.AppendActorAsync(tenantId, new AuditEntry("INVOICE_BULK_SIGN", "SigningQueue", tenantId.ToString(), Data: new { requested = ids.Length, signed = results.Count(r => r.Signed) }), ct);
        return results;
    }

    public async Task<int> RetryAsync(Guid tenantId, IReadOnlyCollection<Guid> jobIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(jobIds);
        var count = await repository.RetryAsync(tenantId, jobIds, clock.UtcNow, ct);
        await audit.AppendActorAsync(tenantId, new AuditEntry("SIGNING_QUEUE_RETRIED", "SigningQueue", tenantId.ToString(), Data: new { count }), ct);
        return count;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "İmza kuyruğu başka bir süreç tarafından eşzamanlı güncellendi.")]
        public static partial void EnqueueRace(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sunucu imzası beklemede. Firma: {TenantId}, {Code}: {Reason}")]
        public static partial void KeyBlocked(ILogger logger, Guid tenantId, string code, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Kuyruktaki fatura imzalanamadı: {InvoiceId} ({Code})")]
        public static partial void JobFailed(ILogger logger, Guid invoiceId, string code, Exception exception);
    }
}
