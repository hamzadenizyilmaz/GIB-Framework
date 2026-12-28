using GIBFramework.Base.Extensions;
using GIBFramework.Models.Signing;
using Microsoft.Data.SqlClient;

namespace GIBFramework.DAL.Signing;

public sealed class SigningRepository(SqlConnectionFactory connections)
{
    private const string OpenStatuses = "'Waiting', 'Signing', 'Failed'";

    private const string PolicyColumns = "TenantId, Method, KeySource, StoreLocation, ModuleName, Thumbprint, KeyApprovedBy, KeyApprovedAt, KeyNoticeDays, AutoApprove, AutoApproveLimit, UpdatedBy, UpdatedAt";

    public async Task<SigningPolicy> PolicyAsync(Guid tenantId, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command($"SELECT {PolicyColumns} FROM dbo.SigningPolicies WHERE TenantId = @t");
        return (await ReadPoliciesAsync(cmd.With("@t", tenantId), ct)).FirstOrDefault() ?? SigningPolicy.Default(tenantId);
    }

    public async Task<IReadOnlyList<SigningPolicy>> KeyPoliciesAsync(CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command($"""
            SELECT {PolicyColumns} FROM dbo.SigningPolicies p WHERE KeySource IS NOT NULL
               AND EXISTS (SELECT 1 FROM dbo.Tenants t WHERE t.Id = p.TenantId AND t.IsActive = 1)
             ORDER BY TenantId;
            """);
        return await ReadPoliciesAsync(cmd, ct);
    }

    public async Task SavePolicyAsync(SigningPolicy policy, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(policy);
        await using var conn = await connections.OpenForTenantAsync(policy.TenantId, ct);
        await using var cmd = conn.Command("""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            UPDATE dbo.SigningPolicies WITH (UPDLOCK, HOLDLOCK)
               SET Method = @method, KeySource = @source, StoreLocation = @store, ModuleName = @module, Thumbprint = @thumb,
                   KeyApprovedBy = @approvedBy, KeyApprovedAt = @approvedAt, KeyNoticeDays = @notice,
                   AutoApprove = @auto, AutoApproveLimit = @limit, UpdatedBy = @by, UpdatedAt = @at
             WHERE TenantId = @t;
            IF @@ROWCOUNT = 0
                INSERT dbo.SigningPolicies (TenantId, Method, KeySource, StoreLocation, ModuleName, Thumbprint, KeyApprovedBy, KeyApprovedAt, KeyNoticeDays, AutoApprove, AutoApproveLimit, UpdatedBy, UpdatedAt)
                VALUES (@t, @method, @source, @store, @module, @thumb, @approvedBy, @approvedAt, @notice, @auto, @limit, @by, @at);
            COMMIT;
            """);
        await cmd.With("@t", policy.TenantId).With("@method", policy.Method.ToString()).With("@source", policy.Key?.Mode.ToString())
            .With("@store", policy.Key?.StoreLocation).With("@module", policy.Key?.Module).With("@thumb", policy.Key?.Thumbprint)
            .With("@approvedBy", policy.KeyApprovedBy).With("@approvedAt", policy.KeyApprovedAt).With("@notice", policy.KeyNoticeDays)
            .With("@auto", policy.AutoApprove).With("@limit", policy.AutoApproveLimit).With("@by", policy.UpdatedBy).With("@at", policy.UpdatedAt)
            .ExecuteNonQueryAsync(ct);
    }

    public async Task SetKeyNoticeAsync(Guid tenantId, int? days, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("UPDATE dbo.SigningPolicies SET KeyNoticeDays = @days WHERE TenantId = @t");
        await cmd.With("@days", days).With("@t", tenantId).ExecuteNonQueryAsync(ct);
    }

    public async Task EnqueueAsync(DbScope scope, Guid tenantId, Guid invoiceId, string requestedBy, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        await using var cmd = scope.Connection.Command($"""
            INSERT dbo.SigningJobs (Id, TenantId, InvoiceId, Status, RequestedBy, CreatedAt, UpdatedAt)
            SELECT @id, @t, @inv, 'Waiting', @by, @now, @now
             WHERE NOT EXISTS (SELECT 1 FROM dbo.SigningJobs WITH (UPDLOCK, HOLDLOCK) WHERE InvoiceId = @inv AND Status IN ({OpenStatuses}));
            """, scope.Transaction);
        await cmd.With("@id", Guid.CreateVersion7(now)).With("@t", tenantId).With("@inv", invoiceId).With("@by", requestedBy).With("@now", now).ExecuteNonQueryAsync(ct);
    }

    public async Task<int> EnqueueApprovedAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command($"""
            INSERT dbo.SigningJobs (Id, TenantId, InvoiceId, Status, RequestedBy, CreatedAt, UpdatedAt)
            SELECT TOP (500) NEWID(), i.TenantId, i.Id, 'Waiting', COALESCE(i.ApprovedBy, i.CreatedBy), @now, @now
              FROM dbo.Invoices i
             WHERE i.Status = 'Approved'
               AND NOT EXISTS (SELECT 1 FROM dbo.SigningJobs j WITH (UPDLOCK, HOLDLOCK) WHERE j.InvoiceId = i.Id AND j.Status IN ({OpenStatuses}))
             ORDER BY i.UpdatedAt;
            """);
        return await cmd.With("@now", now).ExecuteNonQueryAsync(ct);
    }

    public async Task CloseAsync(DbScope scope, Guid invoiceId, SigningJobStatus status, string? channel, string? signerSubject, string actor, Guid? deviceId, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        await using var cmd = scope.Connection.Command($"""
            UPDATE dbo.SigningJobs
               SET Status = @s, Channel = @channel, SignerSubject = @subject, SignedBy = @by, DeviceId = @device, LeaseId = NULL, LeaseUntil = NULL, NextAttemptAt = NULL,
                   ErrorCode = CASE WHEN @s = 'Signed' THEN NULL ELSE ErrorCode END, Error = CASE WHEN @s = 'Signed' THEN NULL ELSE Error END,
                   UpdatedAt = @now, CompletedAt = @now
             WHERE InvoiceId = @inv AND Status IN ({OpenStatuses});
            """, scope.Transaction);
        await cmd.With("@s", status.ToString()).With("@channel", channel).With("@subject", signerSubject is { Length: > 500 } ? signerSubject[..500] : signerSubject)
            .With("@by", status == SigningJobStatus.Signed ? actor : null).With("@device", deviceId).With("@inv", invoiceId).With("@now", now).ExecuteNonQueryAsync(ct);
    }

    public async Task RecordErrorAsync(DbScope scope, Guid invoiceId, string code, string message, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        await using var cmd = scope.Connection.Command($"""
            UPDATE dbo.SigningJobs
               SET ErrorCode = @code, Error = @error, Attempts = Attempts + CASE WHEN Status = 'Signing' THEN 0 ELSE 1 END, UpdatedAt = @now
             WHERE InvoiceId = @inv AND Status IN ({OpenStatuses});
            """, scope.Transaction);
        await cmd.With("@code", code).With("@error", Trim(message)).With("@inv", invoiceId).With("@now", now).ExecuteNonQueryAsync(ct);
    }

    public async Task<SigningJobLease?> ClaimAsync(Guid tenantId, DateTimeOffset now, TimeSpan lease, TimeSpan abandonedAfter, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            WITH due AS (
                SELECT TOP (1) j.* FROM dbo.SigningJobs j WITH (UPDLOCK, READPAST, ROWLOCK)
                 WHERE j.TenantId = @t
                   AND ((j.Status = 'Waiting' AND (j.NextAttemptAt IS NULL OR j.NextAttemptAt <= @now)) OR (j.Status = 'Signing' AND j.LeaseUntil < @now))
                   AND EXISTS (SELECT 1 FROM dbo.Invoices i WHERE i.Id = j.InvoiceId AND (i.Status = 'Approved' OR (i.Status = 'Signing' AND i.UpdatedAt < @abandoned)))
                 ORDER BY j.CreatedAt, j.Id)
            UPDATE due SET Status = 'Signing', Attempts = Attempts + 1, LeaseId = @lease, LeaseUntil = @until, UpdatedAt = @now
            OUTPUT inserted.Id, inserted.InvoiceId, inserted.Attempts;
            """);
        var leaseId = Guid.NewGuid();
        cmd.With("@t", tenantId).With("@now", now).With("@lease", leaseId).With("@until", now + lease).With("@abandoned", now - abandonedAfter);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new SigningJobLease(r.GetGuid(0), r.GetGuid(1), leaseId, r.GetInt32(2)) : null;
    }

    public async Task ReleaseAsync(Guid tenantId, SigningJobLease job, SigningJobStatus status, DateTimeOffset? nextAttemptAt, string code, string error, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            UPDATE dbo.SigningJobs SET Status = @s, NextAttemptAt = @next, LeaseId = NULL, LeaseUntil = NULL, ErrorCode = @code, Error = @error, UpdatedAt = @now
             WHERE Id = @id AND TenantId = @t AND LeaseId = @lease;
            """);
        await cmd.With("@s", status.ToString()).With("@next", nextAttemptAt).With("@code", code).With("@error", Trim(error)).With("@now", now)
            .With("@id", job.Id).With("@t", tenantId).With("@lease", job.LeaseId).ExecuteNonQueryAsync(ct);
    }

    public async Task<int> BlockAsync(Guid tenantId, string code, string error, DateTimeOffset now, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            UPDATE dbo.SigningJobs SET ErrorCode = @code, Error = @error, UpdatedAt = @now
             WHERE TenantId = @t AND Status = 'Waiting' AND (Error IS NULL OR Error <> @error);
            """);
        return await cmd.With("@code", code).With("@error", Trim(error)).With("@now", now).With("@t", tenantId).ExecuteNonQueryAsync(ct);
    }

    public async Task<int> RetryAsync(Guid tenantId, IReadOnlyCollection<Guid> ids, DateTimeOffset now, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            UPDATE dbo.SigningJobs SET Status = 'Waiting', Attempts = 0, NextAttemptAt = NULL, ErrorCode = NULL, Error = NULL, UpdatedAt = @now
             WHERE TenantId = @t AND Status IN ('Waiting', 'Failed')
               AND (@all = 1 OR Id IN (SELECT TRY_CONVERT(uniqueidentifier, value) FROM OPENJSON(@ids)));
            """);
        return await cmd.With("@now", now).With("@t", tenantId).With("@all", ids.Count == 0).WithMax("@ids", JsonDefaults.Serialize(ids)).ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> HasDueAsync(Guid tenantId, DateTimeOffset now, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.SigningJobs WHERE TenantId = @t
                AND ((Status = 'Waiting' AND (NextAttemptAt IS NULL OR NextAttemptAt <= @now)) OR (Status = 'Signing' AND LeaseUntil < @now))) THEN 1 ELSE 0 END;
            """);
        return await cmd.With("@t", tenantId).With("@now", now).ExecuteScalarAsync(ct) is 1;
    }

    public async Task<SigningJobCounts> CountsAsync(Guid tenantId, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command($"SELECT Status, COUNT(*) FROM dbo.SigningJobs WHERE TenantId = @t AND Status IN ({OpenStatuses}) GROUP BY Status");
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        await using var r = await cmd.With("@t", tenantId).ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) counts[r.GetString(0)] = r.GetInt32(1);
        return new SigningJobCounts(counts.GetValueOrDefault("Waiting"), counts.GetValueOrDefault("Signing"), counts.GetValueOrDefault("Failed"));
    }

    public async Task<SigningJobPage> JobsAsync(Guid tenantId, string view, int page, int pageSize, CancellationToken ct)
    {
        var filter = view switch
        {
            "open" => $"j.Status IN ({OpenStatuses})",
            "errors" => "j.ErrorCode IS NOT NULL",
            "history" => "j.Status IN ('Signed', 'Cancelled')",
            _ => throw new ValidationFailedException("SIGN_QUEUE_VIEW", "Geçersiz imza kuyruğu görünümü.", []),
        };
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command($"""
            SELECT j.*, i.DocumentNumber, i.DraftNumber, i.CustomerTitle, i.DocumentType, i.IssueDate, i.PayableAmount, i.Currency, COUNT(*) OVER () AS Total
              FROM dbo.SigningJobs j JOIN dbo.Invoices i ON i.Id = j.InvoiceId AND i.TenantId = j.TenantId
             WHERE j.TenantId = @t AND {filter}
             ORDER BY {(view == "open" ? "j.CreatedAt, j.Id" : "j.UpdatedAt DESC, j.Id")}
             OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;
            """);
        cmd.With("@t", tenantId).With("@skip", (page - 1) * pageSize).With("@take", pageSize);
        var items = new List<SigningJob>();
        var total = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            total = r.Get<int>("Total");
            items.Add(new SigningJob(r.Get<Guid>("Id"), r.Get<Guid>("InvoiceId"), Enum.Parse<SigningJobStatus>(r.Get<string>("Status")), r.GetNullableString("Channel"),
                r.Get<int>("Attempts"), r.GetNullableDateTimeOffset("NextAttemptAt"), r.GetNullableGuid("DeviceId"), r.GetNullableString("SignerSubject"), r.GetNullableString("SignedBy"),
                r.GetNullableString("ErrorCode"), r.GetNullableString("Error"), r.Get<string>("RequestedBy"), r.Get<DateTimeOffset>("CreatedAt"), r.Get<DateTimeOffset>("UpdatedAt"),
                r.GetNullableDateTimeOffset("CompletedAt"), r.GetNullableString("DocumentNumber"), r.GetNullableString("DraftNumber"), r.GetNullableString("CustomerTitle"),
                r.Get<string>("DocumentType"), r.GetNullableDateOnly("IssueDate")!.Value, r.Get<decimal>("PayableAmount"), r.Get<string>("Currency")));
        }

        return new SigningJobPage(items, total, page, pageSize);
    }

    public async Task<bool> SeenAsync(Guid tenantId, SigningDevice device, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(device);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            UPDATE dbo.SigningDevices WITH (UPDLOCK, HOLDLOCK)
               SET UserId = @user, Name = @name, AppVersion = @version, CertificatesJson = @certs, LastSeenAt = @now
             WHERE TenantId = @t AND Id = @id AND RevokedAt IS NULL;
            IF @@ROWCOUNT = 0 AND NOT EXISTS (SELECT 1 FROM dbo.SigningDevices WHERE TenantId = @t AND Id = @id)
                INSERT dbo.SigningDevices (Id, TenantId, UserId, Name, AppVersion, CertificatesJson, CreatedAt, LastSeenAt)
                VALUES (@id, @t, @user, @name, @version, @certs, @now, @now);
            COMMIT;
            SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.SigningDevices WHERE TenantId = @t AND Id = @id AND RevokedAt IS NULL) THEN 1 ELSE 0 END;
            """);
        return await cmd.With("@id", device.Id).With("@t", tenantId).With("@user", device.UserId).With("@name", device.Name).With("@version", device.AppVersion)
            .WithMax("@certs", JsonDefaults.Serialize(device.Certificates)).With("@now", device.LastSeenAt).ExecuteScalarAsync(ct) is 1;
    }

    public async Task<IReadOnlyList<SigningDevice>> DevicesAsync(Guid tenantId, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("SELECT TOP (200) * FROM dbo.SigningDevices WHERE TenantId = @t ORDER BY CASE WHEN RevokedAt IS NULL THEN 0 ELSE 1 END, LastSeenAt DESC");
        return [.. (await ReadDevicesAsync(cmd.With("@t", tenantId), ct)).Select(d => d.Device)];
    }

    public async Task<IReadOnlyList<(Guid TenantId, SigningDevice Device)>> ActiveDevicesAsync(DateTimeOffset seenAfter, CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        await using var cmd = conn.Command("""
            SELECT d.* FROM dbo.SigningDevices d JOIN dbo.Tenants t ON t.Id = d.TenantId AND t.IsActive = 1
             WHERE d.RevokedAt IS NULL AND d.LastSeenAt >= @after ORDER BY d.TenantId, d.Id;
            """);
        return await ReadDevicesAsync(cmd.With("@after", seenAfter), ct);
    }

    public async Task SetDeviceNoticeAsync(Guid tenantId, Guid id, int? days, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("UPDATE dbo.SigningDevices SET NoticeDays = @days WHERE TenantId = @t AND Id = @id");
        await cmd.With("@days", days).With("@t", tenantId).With("@id", id).ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> RevokeDeviceAsync(Guid tenantId, Guid id, string actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("UPDATE dbo.SigningDevices SET RevokedBy = @by, RevokedAt = @now WHERE TenantId = @t AND Id = @id AND RevokedAt IS NULL");
        return await cmd.With("@by", actor).With("@now", now).With("@t", tenantId).With("@id", id).ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> RestoreDeviceAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("UPDATE dbo.SigningDevices SET RevokedBy = NULL, RevokedAt = NULL WHERE TenantId = @t AND Id = @id AND RevokedAt IS NOT NULL");
        return await cmd.With("@t", tenantId).With("@id", id).ExecuteNonQueryAsync(ct) == 1;
    }

    private static string Trim(string value) => value.Length > 1000 ? value[..1000] : value;

    private static async Task<List<SigningPolicy>> ReadPoliciesAsync(SqlCommand cmd, CancellationToken ct)
    {
        var list = new List<SigningPolicy>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var key = r.GetNullableString("KeySource") is { } source
                ? new SigningKeyReference(Enum.Parse<SigningMode>(source), r.Get<string>("Thumbprint"), r.GetNullableString("StoreLocation"), r.GetNullableString("ModuleName"))
                : null;
            list.Add(new SigningPolicy(r.Get<Guid>("TenantId"), Enum.Parse<SigningMethod>(r.Get<string>("Method")), key, r.GetNullableString("KeyApprovedBy"),
                r.GetNullableDateTimeOffset("KeyApprovedAt"), r["KeyNoticeDays"] as int?, r.Get<bool>("AutoApprove"), r["AutoApproveLimit"] as decimal?,
                r.Get<string>("UpdatedBy"), r.Get<DateTimeOffset>("UpdatedAt")));
        }

        return list;
    }

    private static async Task<List<(Guid TenantId, SigningDevice Device)>> ReadDevicesAsync(SqlCommand cmd, CancellationToken ct)
    {
        var list = new List<(Guid, SigningDevice)>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add((r.Get<Guid>("TenantId"), new SigningDevice(r.Get<Guid>("Id"), r.Get<string>("UserId"), r.Get<string>("Name"), r.GetNullableString("AppVersion"),
                JsonDefaults.Deserialize<List<DeviceCertificate>>(r.Get<string>("CertificatesJson")), r["NoticeDays"] as int?, r.Get<DateTimeOffset>("CreatedAt"),
                r.Get<DateTimeOffset>("LastSeenAt"), r.GetNullableString("RevokedBy"), r.GetNullableDateTimeOffset("RevokedAt"))));
        }

        return list;
    }
}
