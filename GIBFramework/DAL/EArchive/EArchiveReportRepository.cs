using GIBFramework.Base.Extensions;
using Microsoft.Data.SqlClient;

namespace GIBFramework.DAL.EArchive;

/// <summary>e-Arşiv raporları ile raporlara ayrılan belge olaylarının kayıtları.</summary>
public sealed class EArchiveReportRepository
{
    /// <summary>
    /// GİB doğrudan e-Arşiv bağlantısıyla düzenlenen belgelerin fatura, iptal ve itiraz olayları; etkin bir rapora ayrılanlar hariç.
    /// Gün, belgenin düzenlenme tarihi; iptal ve itirazda kaydın Türkiye tarihidir.
    /// </summary>
    private const string PendingEvents = """
        WITH Issued AS (
            SELECT i.Id, i.TenantId, i.DocumentNumber, i.IssueDate
              FROM dbo.Invoices i
             WHERE i.TenantId = @t AND i.DocumentType = 'EArsiv' AND i.DocumentNumber IS NOT NULL AND i.SignedXmlSha256 IS NOT NULL
               AND i.Status IN ('Sent', 'Delivered', 'Cancelled', 'Objected')
               AND i.GibConnectionJson IS NOT NULL
               AND JSON_VALUE(i.GibConnectionJson, '$.documentType') = 'EArsiv' AND JSON_VALUE(i.GibConnectionJson, '$.environment') = @env),
        Events AS (
            SELECT 'Invoice' AS Kind, Id AS InvoiceId, CONVERT(uniqueidentifier, NULL) AS ActionId, IssueDate AS Day, DocumentNumber FROM Issued
            UNION ALL
            SELECT CASE a.Kind WHEN 'Cancellation' THEN 'Cancellation' ELSE 'Objection' END, a.InvoiceId, a.Id,
                   CONVERT(date, a.CreatedAt AT TIME ZONE 'Turkey Standard Time'), i.DocumentNumber
              FROM dbo.InvoiceActions a JOIN Issued i ON i.Id = a.InvoiceId
             WHERE a.TenantId = @t AND (a.Kind = 'Objection' OR (a.Kind = 'Cancellation' AND a.Status = 'Completed')))
        SELECT e.Kind, e.InvoiceId, e.ActionId, e.Day, e.DocumentNumber,
               CONVERT(bit, CASE WHEN EXISTS (
                   SELECT 1 FROM dbo.EArchiveReportItems x WHERE x.TenantId = @t AND x.IsActive = 0 AND x.InvoiceId = e.InvoiceId AND x.Kind = e.Kind
                      AND (x.ActionId = e.ActionId OR (x.ActionId IS NULL AND e.ActionId IS NULL))) THEN 1 ELSE 0 END) AS PreviouslyRejected
          FROM Events e
         WHERE e.Day < @today AND (@day IS NULL OR e.Day = @day)
           AND NOT EXISTS (
                   SELECT 1 FROM dbo.EArchiveReportItems x WHERE x.TenantId = @t AND x.IsActive = 1 AND x.InvoiceId = e.InvoiceId AND x.Kind = e.Kind
                      AND (x.ActionId = e.ActionId OR (x.ActionId IS NULL AND e.ActionId IS NULL)))
        """;

    public async Task<IReadOnlyList<EArchiveEvent>> PendingAsync(SqlConnection conn, Guid tenantId, GibPortalEnvironment environment, DateOnly today, DateOnly? day,
        CancellationToken ct, SqlTransaction? transaction = null)
    {
        await using var cmd = conn.Command(PendingEvents + " ORDER BY e.Day, e.DocumentNumber, e.Kind;", transaction)
            .With("@t", tenantId).With("@env", environment.ToString()).With("@today", today).With("@day", day);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var events = new List<EArchiveEvent>();
        while (await r.ReadAsync(ct))
        {
            events.Add(new EArchiveEvent(Enum.Parse<EArchiveItemKind>(r.GetString(0)), r.GetGuid(1), r.GetNullableGuid(2),
                DateOnly.FromDateTime(r.GetDateTime(3)), r.GetNullableString(4), r.GetBoolean(5)));
        }
        return events;
    }

    public async Task<int> NextSectionAsync(DbScope scope, Guid tenantId, DateOnly day, CancellationToken ct)
    {
        await using var cmd = scope.Connection.Command(
            "SELECT ISNULL(MAX(SectionNo), 0) + 1 FROM dbo.EArchiveReports WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @t AND PeriodDate = @d", scope.Transaction);
        return (int)(await cmd.With("@t", tenantId).With("@d", day).ExecuteScalarAsync(ct))!;
    }

    public async Task InsertAsync(DbScope scope, EArchiveReport report, IReadOnlyList<EArchiveEvent> events, CancellationToken ct)
    {
        await using (var cmd = scope.Connection.Command("""
            INSERT dbo.EArchiveReports (Id, TenantId, PeriodDate, SectionNo, TaxId, Status, ConnectionJson, InvoiceCount, CancellationCount, ObjectionCount,
                                        NextAttemptAt, CreatedBy, CreatedAt, UpdatedAt)
            VALUES (@id, @t, @d, @s, @tax, @status, @conn, @i, @c, @o, @next, @by, @now, @now);
            """, scope.Transaction))
        {
            cmd.With("@id", report.Id).With("@t", report.TenantId).With("@d", report.PeriodDate).With("@s", report.SectionNo).With("@tax", report.TaxId)
                .With("@status", report.Status.ToString()).With("@conn", JsonDefaults.Serialize(report.Connection)).With("@i", report.InvoiceCount)
                .With("@c", report.CancellationCount).With("@o", report.ObjectionCount).With("@next", report.NextAttemptAt)
                .With("@by", report.CreatedBy).With("@now", report.CreatedAt);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await using var items = scope.Connection.Command("""
            INSERT dbo.EArchiveReportItems (TenantId, ReportId, Kind, InvoiceId, ActionId)
            SELECT @t, @id, j.Kind, j.InvoiceId, j.ActionId
              FROM OPENJSON(@items) WITH (Kind varchar(12) '$.kind', InvoiceId uniqueidentifier '$.invoiceId', ActionId uniqueidentifier '$.actionId') j;
            """, scope.Transaction);
        items.With("@t", report.TenantId).With("@id", report.Id)
            .WithMax("@items", JsonDefaults.Serialize(events.Select(e => new { e.Kind, e.InvoiceId, e.ActionId })));
        await items.ExecuteNonQueryAsync(ct);
    }

    public async Task UpdateAsync(DbScope scope, EArchiveReport report, CancellationToken ct)
    {
        await using (var cmd = scope.Connection.Command("""
            UPDATE dbo.EArchiveReports
               SET Status = @status, PackageSha256 = @sha, VaultSequence = @seq, SignedAt = @signed, SentAt = @sent, CompletedAt = @completed, GibCode = @code,
                   GibMessage = @msg, LastError = @err, AttemptCount = @attempts, NextAttemptAt = @next, UpdatedAt = @now
             WHERE Id = @id AND TenantId = @t;
            """, scope.Transaction))
        {
            cmd.With("@status", report.Status.ToString()).With("@sha", report.PackageSha256).With("@seq", report.VaultSequence).With("@signed", report.SignedAt)
                .With("@sent", report.SentAt).With("@completed", report.CompletedAt).With("@code", report.GibCode).With("@msg", Cut(report.GibMessage, 1000))
                .With("@err", Cut(report.LastError, 2000)).With("@attempts", report.AttemptCount).With("@next", report.NextAttemptAt).With("@now", report.UpdatedAt)
                .With("@id", report.Id).With("@t", report.TenantId);
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new NotFoundException("e-Arşiv raporu bulunamadı.");
        }

        if (report.Status != EArchiveReportStatus.Rejected) return;
        await using var release = scope.Connection.Command("UPDATE dbo.EArchiveReportItems SET IsActive = 0 WHERE TenantId = @t AND ReportId = @id", scope.Transaction);
        await release.With("@t", report.TenantId).With("@id", report.Id).ExecuteNonQueryAsync(ct);
    }

    public async Task<EArchiveReport?> GetAsync(SqlConnection conn, Guid tenantId, Guid id, CancellationToken ct)
    {
        await using var cmd = conn.Command("SELECT * FROM dbo.EArchiveReports WHERE TenantId = @t AND Id = @id").With("@t", tenantId).With("@id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    public async Task<(IReadOnlyList<EArchiveReport> Items, int Total)> ListAsync(SqlConnection conn, Guid tenantId, EArchiveReportStatus? status, Guid? invoiceId,
        int page, int pageSize, CancellationToken ct)
    {
        const string filter = """
             WHERE r.TenantId = @t AND (@status IS NULL OR r.Status = @status)
               AND (@invoice IS NULL OR EXISTS (SELECT 1 FROM dbo.EArchiveReportItems x WHERE x.TenantId = @t AND x.ReportId = r.Id AND x.InvoiceId = @invoice))
            """;
        await using var count = conn.Command("SELECT COUNT(*) FROM dbo.EArchiveReports r" + filter)
            .With("@t", tenantId).With("@status", status?.ToString()).With("@invoice", invoiceId);
        var total = (int)(await count.ExecuteScalarAsync(ct))!;
        await using var cmd = conn.Command("SELECT r.* FROM dbo.EArchiveReports r" + filter
                + " ORDER BY r.PeriodDate DESC, r.SectionNo DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;")
            .With("@t", tenantId).With("@status", status?.ToString()).With("@invoice", invoiceId).With("@skip", (page - 1) * pageSize).With("@take", pageSize);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var reports = new List<EArchiveReport>();
        while (await r.ReadAsync(ct)) reports.Add(Read(r));
        return (reports, total);
    }

    public async Task<IReadOnlyList<EArchiveEvent>> EventsAsync(SqlConnection conn, EArchiveReport report, CancellationToken ct)
    {
        await using var cmd = conn.Command("SELECT Kind, InvoiceId, ActionId FROM dbo.EArchiveReportItems WHERE TenantId = @t AND ReportId = @id ORDER BY Id")
            .With("@t", report.TenantId).With("@id", report.Id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var events = new List<EArchiveEvent>();
        while (await r.ReadAsync(ct))
        {
            events.Add(new EArchiveEvent(Enum.Parse<EArchiveItemKind>(r.GetString(0)), r.GetGuid(1), r.GetNullableGuid(2), report.PeriodDate, null, false));
        }
        return events;
    }

    public async Task<IReadOnlyList<EArchiveReportItemView>> ItemsAsync(SqlConnection conn, Guid tenantId, Guid reportId, int take, CancellationToken ct)
    {
        await using var cmd = conn.Command("""
            SELECT TOP (@take) x.Kind, x.InvoiceId, i.DocumentNumber, JSON_VALUE(i.ContentJson, '$.customer.title') AS Title, i.PayableAmount, i.Currency
              FROM dbo.EArchiveReportItems x JOIN dbo.Invoices i ON i.Id = x.InvoiceId AND i.TenantId = @t
             WHERE x.TenantId = @t AND x.ReportId = @id ORDER BY x.Id;
            """).With("@take", take).With("@t", tenantId).With("@id", reportId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var items = new List<EArchiveReportItemView>();
        while (await r.ReadAsync(ct))
        {
            items.Add(new EArchiveReportItemView(Enum.Parse<EArchiveItemKind>(r.GetString(0)), r.GetGuid(1), r.GetNullableString(2), r.GetNullableString(3),
                r.GetDecimal(4), r.GetString(5).Trim()));
        }
        return items;
    }

    /// <summary>Zamanı gelen açık raporlar; sistem bağlantısı ister.</summary>
    public async Task<IReadOnlyList<(Guid TenantId, Guid Id)>> DueAsync(SqlConnection system, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = system.Command("""
            SELECT TOP (200) TenantId, Id FROM dbo.EArchiveReports
             WHERE NextAttemptAt IS NOT NULL AND NextAttemptAt <= @now AND Status NOT IN ('Accepted', 'Rejected') ORDER BY NextAttemptAt;
            """).With("@now", now);
        return await PairsAsync(cmd, ct);
    }

    /// <summary>GİB e-Arşiv bağlantısı olan firmalar; sistem bağlantısı ister.</summary>
    public async Task<IReadOnlyList<Guid>> TenantsAsync(SqlConnection system, CancellationToken ct)
    {
        await using var cmd = system.Command("SELECT DISTINCT TenantId, TenantId FROM dbo.ApiProviderProfiles WHERE Provider = N'GibDirectEArsiv' AND IsActive = 1 AND IsDefault = 1 AND OwnerUserId IS NULL");
        return [.. (await PairsAsync(cmd, ct)).Select(p => p.TenantId)];
    }

    private static async Task<List<(Guid TenantId, Guid Id)>> PairsAsync(SqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var pairs = new List<(Guid, Guid)>();
        while (await r.ReadAsync(ct)) pairs.Add((r.GetGuid(0), r.GetGuid(1)));
        return pairs;
    }

    private static string? Cut(string? value, int length) => value is null || value.Length <= length ? value : value[..length];

    private static EArchiveReport Read(SqlDataReader r) => new()
    {
        Id = r.Get<Guid>("Id"),
        TenantId = r.Get<Guid>("TenantId"),
        PeriodDate = r.GetNullableDateOnly("PeriodDate")!.Value,
        SectionNo = r.Get<int>("SectionNo"),
        TaxId = r.Get<string>("TaxId"),
        Status = Enum.Parse<EArchiveReportStatus>(r.Get<string>("Status")),
        Connection = JsonDefaults.Deserialize<GibConnection>(r.Get<string>("ConnectionJson")),
        InvoiceCount = r.Get<int>("InvoiceCount"),
        CancellationCount = r.Get<int>("CancellationCount"),
        ObjectionCount = r.Get<int>("ObjectionCount"),
        PackageSha256 = r.GetNullableString("PackageSha256"),
        VaultSequence = r["VaultSequence"] as int?,
        SignedAt = r.GetNullableDateTimeOffset("SignedAt"),
        SentAt = r.GetNullableDateTimeOffset("SentAt"),
        CompletedAt = r.GetNullableDateTimeOffset("CompletedAt"),
        GibCode = r["GibCode"] as int?,
        GibMessage = r.GetNullableString("GibMessage"),
        LastError = r.GetNullableString("LastError"),
        AttemptCount = r.Get<int>("AttemptCount"),
        NextAttemptAt = r.GetNullableDateTimeOffset("NextAttemptAt"),
        CreatedBy = r.Get<string>("CreatedBy"),
        CreatedAt = r.Get<DateTimeOffset>("CreatedAt"),
        UpdatedAt = r.Get<DateTimeOffset>("UpdatedAt"),
    };
}
