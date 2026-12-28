using Microsoft.Data.SqlClient;
using GIBFramework.Base.Extensions;

namespace GIBFramework.DAL.Invoices;

public sealed record InvoiceQuery(
    DocumentStatus? Status,
    DateOnly? From,
    DateOnly? To,
    string? CustomerTaxId,
    int Take = 50,
    int Skip = 0,
    EDocumentType? DocumentType = null,
    string? Search = null,
    string? Task = null,
    string? Actor = null,
    InvoiceTypeCode? TypeCode = null,
    bool OutgoingOnly = false)
{
    public const int MaxTake = 500;
}

public sealed record InvoiceSummary(
    Guid Id,
    Guid Ettn,
    string? DocumentNumber,
    string? DraftNumber,
    EDocumentType DocumentType,
    InvoiceProfile Profile,
    DocumentStatus Status,
    DateOnly IssueDate,
    string CustomerTaxId,
    string? CustomerTitle,
    decimal PayableAmount,
    string Currency,
    IssuanceChannel IssuanceChannel,
    string CreatedBy,
    DateTimeOffset UpdatedAt,
    InvoiceTypeCode TypeCode = InvoiceTypeCode.SATIS,
    EttnStatus EttnStatus = EttnStatus.LocalDraft);

public sealed record InvoicePage(IReadOnlyList<InvoiceSummary> Items, int Total);
public sealed record InvoiceOverviewRow(DateOnly? Month, EDocumentType DocumentType, DocumentStatus Status, string Currency, int Count, decimal Amount);

public sealed record InvoiceHistoryEntry(DocumentStatus? From, DocumentStatus To, string Actor, string? Note, DateTimeOffset At);

public interface IInvoiceRepository
{
    Task InsertAsync(Invoice invoice, DbScope scope, CancellationToken cancellationToken);

    Task UpdateAsync(Invoice invoice, DbScope scope, CancellationToken cancellationToken);

    Task<Invoice?> GetAsync(SqlConnection connection, Guid tenantId, Guid id, CancellationToken cancellationToken, SqlTransaction? transaction = null);

    Task<Invoice?> GetByIdSystemAsync(SqlConnection systemConnection, Guid id, CancellationToken cancellationToken);

    Task<Invoice?> GetByIdempotencyKeyAsync(SqlConnection connection, Guid tenantId, string key, CancellationToken cancellationToken);

    Task<InvoicePage> ListAsync(SqlConnection connection, Guid tenantId, InvoiceQuery query, CancellationToken cancellationToken);
    Task<IReadOnlyList<InvoiceOverviewRow>> OverviewAsync(SqlConnection connection, Guid tenantId, DateOnly from, DateOnly through, CancellationToken ct);

    Task AddHistoryAsync(DbScope scope, Invoice invoice, DocumentStatus? from, string actor, string? note, CancellationToken cancellationToken);

    Task<IReadOnlyList<InvoiceHistoryEntry>> GetHistoryAsync(SqlConnection connection, Guid tenantId, Guid id, CancellationToken cancellationToken);
    Task<DateTimeOffset?> GetDeliveredAtAsync(SqlConnection connection, Guid tenantId, Guid id, CancellationToken cancellationToken, SqlTransaction? transaction = null);

    Task<IReadOnlyList<(Guid TenantId, Guid Id, DateTimeOffset UpdatedAt)>> FindByStatusAsync(SqlConnection systemConnection, IReadOnlyList<DocumentStatus> statuses, DateTimeOffset updatedBefore, int take, CancellationToken cancellationToken, (DateTimeOffset UpdatedAt, Guid Id)? after = null);

    Task InsertActionAsync(InvoiceAction action, DbScope scope, CancellationToken cancellationToken);

    Task<IReadOnlyList<InvoiceAction>> GetActionsAsync(SqlConnection connection, Guid tenantId, Guid invoiceId, CancellationToken cancellationToken, SqlTransaction? transaction = null);
}

public sealed class InvoiceRepository : IInvoiceRepository
{
    private const int UniqueViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task InsertAsync(Invoice invoice, DbScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(scope);
        await using var cmd = scope.Connection.Command("""
            INSERT dbo.Invoices (Id, TenantId, Ettn, DocumentNumber, DraftNumber, DocumentType, Profile, TypeCode, Status, IssueDate, CustomerTaxId, Currency,
                                 PayableAmount, IdempotencyKey, ContentJson, DecisionJson, SignedXmlSha256, ProviderReference, LastError, GibConnectionJson,
                                 CreatedBy, CreatedAt, ApprovedBy, ApprovedAt, SignedBy, SignedAt, TransmittedAt, UpdatedAt)
            VALUES (@id, @t, @ettn, @num, @draft, @dt, @p, @tc, @s, @d, @c, @cur, @pay, @idem, @content, @decision, @sha, @pr, @err, @gib,
                    @cb, @ca, @ab, @aa, @sb, @sa, @ta, @u);
            SELECT RowVersion FROM dbo.Invoices WHERE Id = @id;
            """, scope.Transaction);
        Bind(cmd, invoice);
        cmd.With("@idem", invoice.IdempotencyKey).With("@cb", invoice.CreatedBy).With("@ca", invoice.CreatedAt);
        try
        {
            invoice.RowVersion = (byte[])(await cmd.ExecuteScalarAsync(cancellationToken))!;
        }
        catch (SqlException ex) when (ex.Number is UniqueViolation or UniqueConstraintViolation)
        {
            throw new ConflictException("INVOICE_DUPLICATE", "Aynı ETTN veya idempotency anahtarına sahip fatura zaten var.");
        }
    }

    public async Task UpdateAsync(Invoice invoice, DbScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(scope);
        await using var cmd = scope.Connection.Command("""
            DECLARE @rv TABLE (RowVersion binary(8));
            UPDATE dbo.Invoices
               SET Ettn = @ettn, DocumentNumber = @num, DocumentType = @dt, Profile = @p, TypeCode = @tc, Status = @s, IssueDate = @d,
                   CustomerTaxId = @c, Currency = @cur, PayableAmount = @pay, ContentJson = @content, DecisionJson = @decision,
                   SignedXmlSha256 = @sha, ProviderReference = @pr, LastError = @err, GibConnectionJson = @gib, ApprovedBy = @ab, ApprovedAt = @aa,
                   SignedBy = @sb, SignedAt = @sa, TransmittedAt = @ta, UpdatedAt = @u
            OUTPUT inserted.RowVersion INTO @rv
             WHERE Id = @id AND TenantId = @t AND RowVersion = @rowversion;
            SELECT RowVersion FROM @rv;
            """, scope.Transaction);
        Bind(cmd, invoice);
        cmd.With("@rowversion", invoice.RowVersion);
        try
        {
            invoice.RowVersion = (byte[]?)await cmd.ExecuteScalarAsync(cancellationToken)
                ?? throw new ConflictException("INVOICE_CONCURRENCY", "Fatura başka bir işlem tarafından değiştirildi; yeniden yükleyip tekrar deneyin.");
        }
        catch (SqlException ex) when (ex.Number is UniqueViolation or UniqueConstraintViolation)
        {
            throw new ConflictException("INVOICE_NUMBER_DUPLICATE", "Belge numarası zaten kullanılmış.");
        }
    }

    public async Task<Invoice?> GetAsync(SqlConnection connection, Guid tenantId, Guid id, CancellationToken cancellationToken, SqlTransaction? transaction = null)
    {
        await using var cmd = connection.Command(
            transaction is null
                ? "SELECT * FROM dbo.Invoices WHERE Id = @id AND TenantId = @t"
                : "SELECT * FROM dbo.Invoices WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND TenantId = @t",
            transaction);
        cmd.With("@id", id).With("@t", tenantId);
        return await ReadSingleAsync(cmd, cancellationToken);
    }

    public async Task<Invoice?> GetByIdSystemAsync(SqlConnection systemConnection, Guid id, CancellationToken cancellationToken)
    {
        await using var cmd = systemConnection.Command("SELECT * FROM dbo.Invoices WHERE Id = @id");
        cmd.With("@id", id);
        return await ReadSingleAsync(cmd, cancellationToken);
    }

    public async Task<Invoice?> GetByIdempotencyKeyAsync(SqlConnection connection, Guid tenantId, string key, CancellationToken cancellationToken)
    {
        await using var cmd = connection.Command("SELECT * FROM dbo.Invoices WHERE TenantId = @t AND IdempotencyKey = @k");
        cmd.With("@t", tenantId).With("@k", key);
        return await ReadSingleAsync(cmd, cancellationToken);
    }

    private const string InvoiceFilterSql = """
             WHERE TenantId = @t
               AND (@s IS NULL OR Status = @s)
               AND (@outOnly = 0 OR Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted'))
               AND (@dt IS NULL OR DocumentType = @dt)
               AND (@tc IS NULL OR TypeCode = @tc)
               AND (@from IS NULL OR IssueDate >= @from)
               AND (@to IS NULL OR IssueDate <= @to)
               AND (@c IS NULL OR CustomerTaxId = @c)
               AND (@task IS NULL
                    OR (@task = 'approve' AND Status = 'AwaitingApproval' AND (@actor IS NULL OR CreatedBy <> @actor))
                    OR (@task = 'sign' AND Status IN ('Approved', 'Signing'))
                    OR (@task = 'send' AND Status IN ('Queued', 'Failed', 'InDoubt'))
                    OR (@task = 'draft' AND Status = 'Draft' AND CreatedBy = @actor))
               AND (@q IS NULL OR CustomerTitle LIKE @q
                    OR (@code IS NOT NULL AND (DocumentNumber LIKE @code OR DraftNumber LIKE @code OR CustomerTaxId LIKE @code)))
            """;

    public async Task<InvoicePage> ListAsync(SqlConnection connection, Guid tenantId, InvoiceQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var search = SqlExtensions.LikePattern(query.Search);
        var source = search is null ? "dbo.Invoices " + InvoiceFilterSql : "#hits";
        var find = search is null ? "" : $"SELECT IssueDate, ClusterKey INTO #hits FROM dbo.Invoices {InvoiceFilterSql};";
        await using var cmd = connection.Command($$"""
            {{find}}
            SELECT COUNT(*) FROM {{source}};
            WITH page AS (
                SELECT IssueDate, ClusterKey FROM {{source}}
                 ORDER BY IssueDate DESC, ClusterKey DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY)
            SELECT i.Id, i.Ettn, i.DocumentNumber, i.DraftNumber, i.DocumentType, i.Profile, i.TypeCode, i.Status, i.IssueDate, i.CustomerTaxId,
                   i.PayableAmount, i.Currency, i.CreatedBy, i.UpdatedAt, i.CustomerTitle, JSON_VALUE(i.ContentJson, '$.issuanceChannel') AS Channel,
                   {{EttnColumns}}
              FROM page p INNER LOOP JOIN dbo.Invoices i ON i.ClusterKey = p.ClusterKey
             ORDER BY p.IssueDate DESC, p.ClusterKey DESC;
            """);
        AddFilters(cmd, tenantId, query, search);
        cmd.With("@skip", Math.Max(query.Skip, 0)).With("@take", Math.Clamp(query.Take, 1, InvoiceQuery.MaxTake));

        var list = new List<InvoiceSummary>();
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        await r.ReadAsync(cancellationToken);
        var total = r.GetInt32(0);
        await r.NextResultAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            var channel = ReadChannel(r);
            var status = Enum.Parse<DocumentStatus>(r.Get<string>("Status"));
            list.Add(new InvoiceSummary(
                r.Get<Guid>("Id"),
                r.Get<Guid>("Ettn"),
                r.GetNullableString("DocumentNumber"),
                r.GetNullableString("DraftNumber"),
                Enum.Parse<EDocumentType>(r.Get<string>("DocumentType")),
                Enum.Parse<InvoiceProfile>(r.Get<string>("Profile")),
                status,
                DateOnly.FromDateTime(r.Get<DateTime>("IssueDate")),
                r.Get<string>("CustomerTaxId"),
                r.GetNullableString("CustomerTitle"),
                r.Get<decimal>("PayableAmount"),
                r.Get<string>("Currency"),
                channel,
                r.Get<string>("CreatedBy"),
                r.Get<DateTimeOffset>("UpdatedAt"),
                Enum.TryParse<InvoiceTypeCode>(r.Get<string>("TypeCode"), out var tc) ? tc : InvoiceTypeCode.SATIS,
                ReadEttnStatus(r, channel, status)));
        }

        return new InvoicePage(list, total);
    }

    internal const string EttnColumns = """
        i.ProviderReference, JSON_VALUE(i.ContentJson, '$.portalEnvironment') AS PortalEnvironment,
                           JSON_VALUE(i.ContentJson, '$.gibConnection.environment') AS ConnectionEnvironment,
                           JSON_VALUE(i.ContentJson, '$.portalEvidenceVerified') AS EvidenceVerified,
                           JSON_VALUE(i.ContentJson, '$.portalSignatureRequested') AS SignatureRequested,
                           JSON_VALUE(i.ContentJson, '$.portalApprovalPending') AS ApprovalPending
        """;

    internal static IssuanceChannel ReadChannel(SqlDataReader r) =>
        Enum.TryParse<IssuanceChannel>(r.GetNullableString("Channel"), out var channel) ? channel : IssuanceChannel.Integrator;

    internal static EttnStatus ReadEttnStatus(SqlDataReader r, IssuanceChannel channel, DocumentStatus status) =>
        Ettn.StatusOf(channel, status, r.GetNullableString("ProviderReference"),
            Enum.TryParse<GibPortalEnvironment>(r.GetNullableString(channel == IssuanceChannel.Integrator ? "ConnectionEnvironment" : "PortalEnvironment"), out var environment) ? environment : null,
            r.GetNullableString("EvidenceVerified") == "true",
            r.GetNullableString("SignatureRequested") == "true" || r.GetNullableString("ApprovalPending") == "true");

    private static void AddFilters(SqlCommand cmd, Guid tenantId, InvoiceQuery query, string? search) =>
        cmd.With("@t", tenantId).With("@s", query.Status?.ToString()).With("@outOnly", query.OutgoingOnly)
            .With("@dt", query.DocumentType?.ToString())
            .With("@tc", query.TypeCode?.ToString())
            .With("@from", query.From?.ToDateTime(TimeOnly.MinValue)).With("@to", query.To?.ToDateTime(TimeOnly.MinValue))
            .With("@c", query.CustomerTaxId).With("@q", search)
            .With("@code", query.Search?.Trim() is { Length: > 0 } text && text.All(char.IsAsciiLetterOrDigit) ? search : null).With("@task", query.Task).With("@actor", query.Actor);

    public async Task<IReadOnlyList<InvoiceOverviewRow>> OverviewAsync(SqlConnection connection, Guid tenantId, DateOnly from, DateOnly through, CancellationToken ct)
    {
        await using var cmd = connection.Command("""
            SELECT v.Month, i.DocumentType, i.Status, i.Currency, COUNT(*) AS InvoiceCount, SUM(CASE WHEN i.TypeCode = 'IADE' THEN -i.PayableAmount ELSE i.PayableAmount END) AS Amount
            FROM dbo.Invoices i
            CROSS APPLY (VALUES (CASE WHEN i.IssueDate BETWEEN @from AND @through
                THEN DATEFROMPARTS(YEAR(i.IssueDate), MONTH(i.IssueDate), 1) END)) v(Month)
            WHERE i.TenantId = @t
            GROUP BY v.Month, i.DocumentType, i.Status, i.Currency
            """);
        cmd.With("@t", tenantId).With("@from", from.ToDateTime(TimeOnly.MinValue)).With("@through", through.ToDateTime(TimeOnly.MinValue));
        var groups = new List<InvoiceOverviewRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            groups.Add(new InvoiceOverviewRow(
                r.IsDBNull(0) ? null : DateOnly.FromDateTime(r.GetDateTime(0)),
                Enum.Parse<EDocumentType>(r.GetString(1)), Enum.Parse<DocumentStatus>(r.GetString(2)), r.GetString(3),
                r.GetInt32(4), r.GetDecimal(5)));
        }

        return groups;
    }

    public async Task AddHistoryAsync(DbScope scope, Invoice invoice, DocumentStatus? from, string actor, string? note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(invoice);
        await using var cmd = scope.Connection.Command("""
            INSERT dbo.InvoiceStatusHistory (TenantId, InvoiceId, FromStatus, ToStatus, Actor, Note, At)
            VALUES (@t, @i, @f, @to, @a, @n, @at)
            """, scope.Transaction);
        cmd.With("@t", invoice.TenantId).With("@i", invoice.Id).With("@f", from?.ToString()).With("@to", invoice.Status.ToString())
            .With("@a", actor).With("@n", note).With("@at", invoice.UpdatedAt);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<DateTimeOffset?> GetDeliveredAtAsync(SqlConnection connection, Guid tenantId, Guid id, CancellationToken cancellationToken, SqlTransaction? transaction = null)
    {
        await using var cmd = connection.Command("SELECT MIN(At) FROM dbo.InvoiceStatusHistory WHERE TenantId = @t AND InvoiceId = @i AND ToStatus = 'Delivered'", transaction);
        cmd.With("@t", tenantId).With("@i", id);
        return await cmd.ExecuteScalarAsync(cancellationToken) as DateTimeOffset?;
    }

    public async Task<IReadOnlyList<InvoiceHistoryEntry>> GetHistoryAsync(SqlConnection connection, Guid tenantId, Guid id, CancellationToken cancellationToken)
    {
        await using var cmd = connection.Command("SELECT * FROM dbo.InvoiceStatusHistory WHERE TenantId = @t AND InvoiceId = @i ORDER BY Id");
        cmd.With("@t", tenantId).With("@i", id);
        var list = new List<InvoiceHistoryEntry>();
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            var from = r.GetNullableString("FromStatus");
            list.Add(new InvoiceHistoryEntry(
                from is null ? null : Enum.Parse<DocumentStatus>(from),
                Enum.Parse<DocumentStatus>(r.Get<string>("ToStatus")),
                r.Get<string>("Actor"),
                r.GetNullableString("Note"),
                r.Get<DateTimeOffset>("At")));
        }

        return list;
    }

    public async Task<IReadOnlyList<(Guid TenantId, Guid Id, DateTimeOffset UpdatedAt)>> FindByStatusAsync(
        SqlConnection systemConnection,
        IReadOnlyList<DocumentStatus> statuses,
        DateTimeOffset updatedBefore,
        int take,
        CancellationToken cancellationToken,
        (DateTimeOffset UpdatedAt, Guid Id)? after = null)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        var statusParameters = statuses.Select((_, index) => $"@status{index}").ToArray();
        await using var cmd = systemConnection.Command($"""
            SELECT TOP (@take) TenantId, Id, UpdatedAt FROM dbo.Invoices
             WHERE Status IN ({string.Join(", ", statusParameters)}) AND UpdatedAt <= @before
               {(after is null ? string.Empty : "AND (UpdatedAt > @afterAt OR (UpdatedAt = @afterAt AND Id > @afterId))")}
             ORDER BY UpdatedAt, Id
            """);
        cmd.With("@take", take).With("@before", updatedBefore);
        if (after is { } last) cmd.With("@afterAt", last.UpdatedAt).With("@afterId", last.Id);
        for (var i = 0; i < statuses.Count; i++)
            cmd.With(statusParameters[i], statuses[i].ToString());
        var list = new List<(Guid, Guid, DateTimeOffset)>();
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            list.Add((r.GetGuid(0), r.GetGuid(1), r.GetFieldValue<DateTimeOffset>(2)));
        }

        return list;
    }

    public async Task InsertActionAsync(InvoiceAction action, DbScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(scope);
        await using var cmd = scope.Connection.Command("""
            INSERT dbo.InvoiceActions (Id, TenantId, InvoiceId, Kind, Method, ReferenceNumber, NotificationDate, Reason, Status, RequestedBy, CreatedAt, ProviderReference)
            VALUES (@id, @t, @i, @k, @m, @ref, @nd, @r, @s, @by, @at, @pr)
            """, scope.Transaction);
        cmd.With("@id", action.Id).With("@t", action.TenantId).With("@i", action.InvoiceId).With("@k", action.Kind.ToString())
            .With("@m", action.Method).With("@ref", action.ReferenceNumber).With("@nd", action.NotificationDate?.ToDateTime(TimeOnly.MinValue))
            .With("@r", action.Reason).With("@s", action.Status).With("@by", action.RequestedBy).With("@at", action.CreatedAt).With("@pr", action.ProviderReference);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<InvoiceAction>> GetActionsAsync(SqlConnection connection, Guid tenantId, Guid invoiceId, CancellationToken cancellationToken, SqlTransaction? transaction = null)
    {
        await using var cmd = connection.Command("SELECT * FROM dbo.InvoiceActions WHERE TenantId = @t AND InvoiceId = @i ORDER BY CreatedAt", transaction);
        cmd.With("@t", tenantId).With("@i", invoiceId);
        var list = new List<InvoiceAction>();
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            list.Add(new InvoiceAction
            {
                Id = r.Get<Guid>("Id"),
                TenantId = r.Get<Guid>("TenantId"),
                InvoiceId = r.Get<Guid>("InvoiceId"),
                Kind = Enum.Parse<InvoiceActionKind>(r.Get<string>("Kind")),
                Method = r.GetNullableString("Method"),
                ReferenceNumber = r.GetNullableString("ReferenceNumber"),
                NotificationDate = r.GetNullableDateOnly("NotificationDate"),
                Reason = r.Get<string>("Reason"),
                Status = r.Get<string>("Status"),
                RequestedBy = r.Get<string>("RequestedBy"),
                CreatedAt = r.Get<DateTimeOffset>("CreatedAt"),
                ProviderReference = r.GetNullableString("ProviderReference"),
            });
        }

        return list;
    }

    private static void Bind(SqlCommand cmd, Invoice invoice)
    {
        cmd.With("@id", invoice.Id).With("@t", invoice.TenantId).With("@ettn", invoice.Uuid).With("@num", invoice.DocumentNumber).With("@draft", invoice.DraftNumber)
            .With("@dt", invoice.DocumentType.ToString()).With("@p", invoice.Profile.ToString()).With("@tc", invoice.TypeCode.ToString())
            .With("@s", invoice.Status.ToString()).With("@d", invoice.IssueDate.ToDateTime(TimeOnly.MinValue)).With("@c", invoice.Customer.TaxId)
            .With("@cur", invoice.Currency).WithDecimal("@pay", invoice.Totals.PayableAmount)
            .WithMax("@content", JsonDefaults.Serialize(InvoiceContent.From(invoice)))
            .WithMax("@decision", invoice.Decision is null ? null : JsonDefaults.Serialize(invoice.Decision))
            .With("@sha", invoice.SignedXmlSha256).With("@pr", invoice.ProviderReference).With("@err", invoice.LastError)
            .With("@gib", invoice.GibConnection is null ? null : JsonDefaults.Serialize(invoice.GibConnection))
            .With("@ab", invoice.ApprovedBy).With("@aa", invoice.ApprovedAt).With("@sb", invoice.SignedBy).With("@sa", invoice.SignedAt)
            .With("@ta", invoice.TransmittedAt).With("@u", invoice.UpdatedAt);
    }

    private static async Task<Invoice?> ReadSingleAsync(SqlCommand cmd, CancellationToken cancellationToken)
    {
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await r.ReadAsync(cancellationToken))
        {
            return null;
        }

        var invoice = new Invoice
        {
            Id = r.Get<Guid>("Id"),
            TenantId = r.Get<Guid>("TenantId"),
            Uuid = r.Get<Guid>("Ettn"),
            DocumentNumber = r.GetNullableString("DocumentNumber"),
            DraftNumber = r.GetNullableString("DraftNumber"),
            Status = Enum.Parse<DocumentStatus>(r.Get<string>("Status")),
            IdempotencyKey = r.Get<string>("IdempotencyKey"),
            SignedXmlSha256 = r.GetNullableString("SignedXmlSha256"),
            ProviderReference = r.GetNullableString("ProviderReference"),
            LastError = r.GetNullableString("LastError"),
            GibConnection = r.GetNullableString("GibConnectionJson") is { } gib ? JsonDefaults.Deserialize<GibConnection>(gib) : null,
            CreatedBy = r.Get<string>("CreatedBy"),
            CreatedAt = r.Get<DateTimeOffset>("CreatedAt"),
            ApprovedBy = r.GetNullableString("ApprovedBy"),
            ApprovedAt = r.GetNullableDateTimeOffset("ApprovedAt"),
            SignedBy = r.GetNullableString("SignedBy"),
            SignedAt = r.GetNullableDateTimeOffset("SignedAt"),
            TransmittedAt = r.GetNullableDateTimeOffset("TransmittedAt"),
            UpdatedAt = r.Get<DateTimeOffset>("UpdatedAt"),
            RowVersion = r.Get<byte[]>("RowVersion"),
        };
        JsonDefaults.Deserialize<InvoiceContent>(r.Get<string>("ContentJson")).ApplyTo(invoice);
        var decision = r.GetNullableString("DecisionJson");
        invoice.Decision = decision is null ? null : JsonDefaults.Deserialize<ComplianceDecision>(decision);
        return invoice;
    }
}

internal sealed record InvoiceContent(
    EDocumentType DocumentType,
    InvoiceProfile Profile,
    InvoiceTypeCode TypeCode,
    DateOnly IssueDate,
    TimeOnly IssueTime,
    DateOnly? DeliveryDate,
    string Currency,
    decimal? ExchangeRate,
    InvoiceParty Supplier,
    InvoiceParty Customer,
    List<InvoiceLine> Lines,
    List<string> Notes,
    bool DespatchRequired,
    string? DespatchNumber,
    DateOnly? DespatchDate,
    string? OrderNumber,
    string SendingType,
    InvoiceTotals Totals,
    IssuanceChannel IssuanceChannel = IssuanceChannel.Integrator,
    GibPortalEnvironment? PortalEnvironment = null,
    bool PortalEvidenceVerified = false,
    bool PortalSignatureRequested = false,
    bool PortalApprovalPending = false,
    string? AccessCode = null,
    List<string>? Tags = null,
    Guid? OrderId = null,
    Guid? CargoShipmentId = null,
    string? DeliveryMode = null,
    string? CargoCarrierCode = null,
    string? CargoCarrierName = null,
    string? CargoCarrierTaxId = null,
    string? CargoTrackingNumber = null,
    DateOnly? OrderDate = null,
    InternetSale? InternetSale = null)
{
    public static InvoiceContent From(Invoice i) => new(
        i.DocumentType, i.Profile, i.TypeCode, i.IssueDate, i.IssueTime, i.DeliveryDate, i.Currency, i.ExchangeRate, i.Supplier, i.Customer,
        i.Lines, i.Notes, i.DespatchRequired, i.DespatchNumber, i.DespatchDate, i.OrderNumber, i.SendingType, i.Totals,
        i.IssuanceChannel, i.PortalEnvironment, i.PortalEvidenceVerified, i.PortalSignatureRequested, i.PortalApprovalPending, i.AccessCode, i.Tags,
        i.OrderId, i.CargoShipmentId, i.DeliveryMode, i.CargoCarrierCode, i.CargoCarrierName, i.CargoCarrierTaxId, i.CargoTrackingNumber,
        i.OrderDate, i.InternetSale);

    public void ApplyTo(Invoice i)
    {
        i.DocumentType = DocumentType;
        i.Profile = Profile;
        i.TypeCode = TypeCode;
        i.IssueDate = IssueDate;
        i.IssueTime = IssueTime;
        i.DeliveryDate = DeliveryDate;
        i.Currency = Currency;
        i.ExchangeRate = ExchangeRate;
        i.Supplier = Supplier;
        i.Customer = Customer;
        i.Lines = Lines;
        i.Notes = Notes;
        i.DespatchRequired = DespatchRequired;
        i.DespatchNumber = DespatchNumber;
        i.DespatchDate = DespatchDate;
        i.OrderNumber = OrderNumber;
        i.SendingType = SendingType;
        i.Totals = Totals;
        i.IssuanceChannel = IssuanceChannel;
        i.PortalEnvironment = PortalEnvironment;
        i.PortalEvidenceVerified = PortalEvidenceVerified;
        i.PortalSignatureRequested = PortalSignatureRequested;
        i.PortalApprovalPending = PortalApprovalPending;
        i.AccessCode = AccessCode;
        i.Tags = Tags ?? [];
        i.OrderId = OrderId;
        i.CargoShipmentId = CargoShipmentId;
        i.DeliveryMode = DeliveryMode;
        i.CargoCarrierCode = CargoCarrierCode;
        i.CargoCarrierName = CargoCarrierName;
        i.CargoCarrierTaxId = CargoCarrierTaxId;
        i.CargoTrackingNumber = CargoTrackingNumber;
        i.OrderDate = OrderDate;
        i.InternetSale = InternetSale;
    }
}
