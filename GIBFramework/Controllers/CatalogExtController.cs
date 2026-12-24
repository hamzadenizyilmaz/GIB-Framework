using System.Globalization;
using System.Text.Json;
using GIBFramework.Base.Extensions;
using GIBFramework.DAL;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Controllers;

public sealed record LedgerEntryDto(
    Guid Id,
    Guid? CustomerId,
    string? CustomerTaxId,
    string CustomerTitle,
    DateOnly EntryDate,
    string Kind,
    string? ReferenceType,
    string? ReferenceId,
    string Description,
    decimal Debit,
    decimal Credit,
    string Currency,
    string CreatedBy,
    DateTimeOffset CreatedAt);

public sealed record CreateLedgerEntryRequest(
    Guid? CustomerId,
    string? CustomerTaxId,
    string CustomerTitle,
    DateOnly EntryDate,
    string Kind,
    string? ReferenceType,
    string? ReferenceId,
    string Description,
    decimal Debit,
    decimal Credit,
    string Currency);

public sealed record CatalogExtensionItemDto(
    Guid Id,
    string Kind,
    string Name,
    string? Code,
    JsonElement Data,
    bool IsActive,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record UpsertCatalogExtensionRequest(
    Guid? Id,
    string Name,
    string? Code,
    JsonElement Data,
    bool IsActive = true);

[ApiController]
[Route("v3/api/catalog-ext")]
[Authorize(Policy = Policies.InvoiceRead)]
public sealed class CatalogExtController(
    SqlConnectionFactory connections,
    IAuditTrail audit,
    ITenantContext context,
    IClock clock) : ControllerBase
{
    private static readonly HashSet<string> AllowedKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "CustomerGroup", "CustomerRisk", "ProductCategory", "Unit", "PriceList",
        "TaxDef", "StockMovement", "OrderRule", "OrderTemplate", "ReportSchedule",
        "DocumentTemplate", "XsltDesign"
    };

    [HttpGet("ledger")]
    public async Task<IActionResult> ListLedger([FromQuery] Guid? customerId, [FromQuery] string? q, [FromQuery] int take = 250, CancellationToken ct = default, [FromQuery] bool includeBalances = false)
    {
        var tenantId = context.RequireTenant();
        var items = await QueryLedgerAsync(tenantId, customerId, q, Math.Clamp(take, 1, 2000), ct);
        if (!includeBalances) return Ok(items);

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT Currency, COUNT_BIG(*), SUM(Debit), SUM(Credit), SUM(Debit - Credit)
              FROM dbo.CustomerLedgerEntries WHERE TenantId = @t
               AND (@cid IS NULL OR CustomerId = @cid)
               AND (@q IS NULL OR CustomerTitle LIKE @q OR CustomerTaxId LIKE @q OR Description LIKE @q)
             GROUP BY Currency ORDER BY Currency
            """);
        cmd.With("@t", tenantId).With("@cid", customerId).With("@q", SqlExtensions.LikePattern(q));
        var balances = new List<object>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            balances.Add(new { currency = reader.GetString(0), count = reader.GetInt64(1),
                debit = reader.GetDecimal(2), credit = reader.GetDecimal(3), net = reader.GetDecimal(4) });
        return Ok(new { items, balances });
    }

    [HttpPost("ledger")]
    [Authorize(Policy = Policies.CatalogManage)]
    public async Task<IActionResult> CreateLedger([FromBody] CreateLedgerEntryRequest req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (string.IsNullOrWhiteSpace(req.CustomerTitle) || string.IsNullOrWhiteSpace(req.Description))
            throw new ValidationFailedException("LEDGER_FIELDS", "Cari unvan ve açıklama zorunludur.", []);
        if (decimal.Round(req.Debit, 2) != req.Debit || decimal.Round(req.Credit, 2) != req.Credit)
            throw new ValidationFailedException("LEDGER_SCALE", "Tutar en fazla iki ondalık basamak içerebilir.", []);
        if (req.Debit < 0 || req.Credit < 0 || (req.Debit == 0 && req.Credit == 0))
            throw new ValidationFailedException("LEDGER_AMOUNT", "Borç veya alacak tutarı sıfırdan büyük olmalıdır.", []);

        var tenantId = context.RequireTenant();
        var actor = context.RequireUser();
        var now = clock.UtcNow;
        var id = Guid.CreateVersion7(now);

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            INSERT dbo.CustomerLedgerEntries
                (Id, TenantId, CustomerId, CustomerTaxId, CustomerTitle, EntryDate, Kind, ReferenceType, ReferenceId, Description, Debit, Credit, Currency, CreatedBy, CreatedAt)
            VALUES
                (@id, @t, @cid, @tax, @title, @dt, @kind, @rt, @ri, @desc, @deb, @cred, @cur, @by, @at);
            """);
        cmd.With("@id", id).With("@t", tenantId).With("@cid", req.CustomerId).With("@tax", req.CustomerTaxId?.Trim())
            .With("@title", req.CustomerTitle.Trim()).With("@dt", req.EntryDate.ToDateTime(TimeOnly.MinValue))
            .With("@kind", string.IsNullOrWhiteSpace(req.Kind) ? "Manual" : req.Kind.Trim())
            .With("@rt", req.ReferenceType?.Trim()).With("@ri", req.ReferenceId?.Trim())
            .With("@desc", req.Description.Trim()).WithDecimal("@deb", req.Debit).WithDecimal("@cred", req.Credit)
            .With("@cur", string.IsNullOrWhiteSpace(req.Currency) ? "TRY" : req.Currency.Trim().ToUpperInvariant())
            .With("@by", actor).With("@at", now);
        await cmd.ExecuteNonQueryAsync(ct);

        await audit.AppendAsync(new AuditEntry("LEDGER_ENTRY_CREATED", "CustomerLedger", id.ToString(), Data: new { req.CustomerTitle, req.Debit, req.Credit }), null, ct);
        return Ok(new LedgerEntryDto(id, req.CustomerId, req.CustomerTaxId?.Trim(), req.CustomerTitle.Trim(), req.EntryDate,
            string.IsNullOrWhiteSpace(req.Kind) ? "Manual" : req.Kind.Trim(), req.ReferenceType?.Trim(), req.ReferenceId?.Trim(),
            req.Description.Trim(), req.Debit, req.Credit, string.IsNullOrWhiteSpace(req.Currency) ? "TRY" : req.Currency.Trim().ToUpperInvariant(), actor, now));
    }

    [HttpDelete("ledger/{id:guid}")]
    [HttpPost("ledger/{id:guid}/delete")]
    [Authorize(Policy = Policies.CatalogManage)]
    public async Task<IActionResult> DeleteLedger(Guid id, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("DELETE FROM dbo.CustomerLedgerEntries WHERE TenantId = @t AND Id = @id");
        var removed = await cmd.With("@t", tenantId).With("@id", id).ExecuteNonQueryAsync(ct) == 1;
        if (removed)
            await audit.AppendAsync(new AuditEntry("LEDGER_ENTRY_DELETED", "CustomerLedger", id.ToString()), null, ct);
        return removed ? NoContent() : NotFound();
    }

    [HttpGet("ledger/export")]
    public async Task<IActionResult> ExportLedger([FromQuery] Guid? customerId, [FromQuery] string? q, [FromQuery] string format = "xlsx", CancellationToken ct = default)
    {
        var tenantId = context.RequireTenant();
        var items = await QueryLedgerAsync(tenantId, customerId, q, ExportService.RowLimit + 1, ct);
        ExportService.RequireSize(items.Count);
        var headers = new[] { "Tarih", "Cari Unvan", "VKN/TCKN", "Tür", "Açıklama", "Borç", "Alacak", "Birim", "Kullanıcı" };
        var rows = items.Select(x => (IReadOnlyList<object?>)[
            x.EntryDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
            x.CustomerTitle,
            x.CustomerTaxId ?? "-",
            x.Kind,
            x.Description,
            x.Debit,
            x.Credit,
            x.Currency,
            x.CreatedBy,
        ]).ToList();

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var pdfRows = rows.Select(r => (IReadOnlyList<string>)[.. r.Select(v => v?.ToString() ?? "-")]).ToList();
            return File(ExportService.BuildTablePdf("Cari Hesap Hareketleri (Ekstre)", "Borç / Alacak Hareket Dökümü", headers, pdfRows), "application/pdf", "cari-hareketler.pdf");
        }

        return File(ExportService.BuildXlsx("Cari Hareketler", headers, rows),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "cari-hareketler.xlsx");
    }

    [HttpGet("items/{kind}")]
    public async Task<IActionResult> ListItems(string kind, CancellationToken ct)
    {
        var normalized = NormalizeKind(kind);
        var tenantId = context.RequireTenant();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT * FROM dbo.CatalogExtensions
             WHERE TenantId = @t AND Kind = @kind
             ORDER BY Name, UpdatedAt DESC
            """);
        cmd.With("@t", tenantId).With("@kind", normalized);

        var list = new List<CatalogExtensionItemDto>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(ReadExt(r));
        }
        return Ok(list);
    }

    [HttpPost("items/{kind}")]
    [Authorize(Policy = Policies.CatalogManage)]
    public async Task<IActionResult> UpsertItem(string kind, [FromBody] UpsertCatalogExtensionRequest req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        var normalized = NormalizeKind(kind);
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationFailedException("CATALOG_EXT_NAME", "Ad alanı zorunludur.", []);

        var tenantId = context.RequireTenant();
        var actor = context.RequireUser();
        var now = clock.UtcNow;
        var id = req.Id ?? Guid.CreateVersion7(now);
        var json = req.Data.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? "{}" : req.Data.GetRawText();

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            MERGE dbo.CatalogExtensions WITH (HOLDLOCK) AS t
            USING (SELECT @id AS Id, @t AS TenantId) AS s ON t.Id = s.Id AND t.TenantId = s.TenantId
            WHEN MATCHED THEN UPDATE SET
                Kind = @kind, Name = @name, Code = @code, DataJson = @json, IsActive = @act, UpdatedAt = @at
            WHEN NOT MATCHED THEN INSERT
                (Id, TenantId, Kind, Name, Code, DataJson, IsActive, CreatedBy, CreatedAt, UpdatedAt)
            VALUES
                (@id, @t, @kind, @name, @code, @json, @act, @by, @at, @at);
            SELECT * FROM dbo.CatalogExtensions WHERE Id = @id AND TenantId = @t;
            """);
        cmd.With("@id", id).With("@t", tenantId).With("@kind", normalized).With("@name", req.Name.Trim())
            .With("@code", req.Code?.Trim()).WithMax("@json", json).With("@act", req.IsActive).With("@by", actor).With("@at", now);

        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        var dto = ReadExt(r);
        await audit.AppendAsync(new AuditEntry("CATALOG_EXT_SAVED", "CatalogExtension", id.ToString(), Data: new { normalized, dto.Name }), null, ct);
        return Ok(dto);
    }

    [HttpDelete("items/{id:guid}")]
    [HttpPost("items/{id:guid}/delete")]
    [Authorize(Policy = Policies.CatalogManage)]
    public async Task<IActionResult> DeleteItem(Guid id, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("DELETE FROM dbo.CatalogExtensions WHERE TenantId = @t AND Id = @id");
        var ok = await cmd.With("@t", tenantId).With("@id", id).ExecuteNonQueryAsync(ct) == 1;
        if (ok)
            await audit.AppendAsync(new AuditEntry("CATALOG_EXT_DELETED", "CatalogExtension", id.ToString()), null, ct);
        return ok ? NoContent() : NotFound();
    }

    private async Task<List<LedgerEntryDto>> QueryLedgerAsync(Guid tenantId, Guid? customerId, string? q, int take, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT TOP (@take) * FROM dbo.CustomerLedgerEntries
             WHERE TenantId = @t
               AND (@cid IS NULL OR CustomerId = @cid)
               AND (@q IS NULL OR CustomerTitle LIKE @q OR CustomerTaxId LIKE @q OR Description LIKE @q)
             ORDER BY EntryDate DESC, CreatedAt DESC, Id DESC
            """);
        cmd.With("@take", Math.Clamp(take, 1, ExportService.RowLimit + 1))
            .With("@t", tenantId)
            .With("@cid", customerId)
            .With("@q", SqlExtensions.LikePattern(q));

        var list = new List<LedgerEntryDto>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new LedgerEntryDto(
                r.Get<Guid>("Id"),
                r.IsDBNull(r.GetOrdinal("CustomerId")) ? null : r.Get<Guid>("CustomerId"),
                r.GetNullableString("CustomerTaxId"),
                r.Get<string>("CustomerTitle"),
                DateOnly.FromDateTime(r.Get<DateTime>("EntryDate")),
                r.Get<string>("Kind"),
                r.GetNullableString("ReferenceType"),
                r.GetNullableString("ReferenceId"),
                r.Get<string>("Description"),
                r.Get<decimal>("Debit"),
                r.Get<decimal>("Credit"),
                r.Get<string>("Currency"),
                r.Get<string>("CreatedBy"),
                r.Get<DateTimeOffset>("CreatedAt")));
        }
        return list;
    }

    private static string NormalizeKind(string kind)
    {
        var trimmed = (kind ?? string.Empty).Trim();
        var match = AllowedKinds.FirstOrDefault(k => string.Equals(k, trimmed, StringComparison.OrdinalIgnoreCase));
        return match ?? throw new ValidationFailedException("CATALOG_EXT_KIND", $"Geçersiz tanım türü: {kind}", []);
    }

    private static CatalogExtensionItemDto ReadExt(SqlDataReader r)
    {
        using var doc = JsonDocument.Parse(r.Get<string>("DataJson"));
        return new CatalogExtensionItemDto(
            r.Get<Guid>("Id"),
            r.Get<string>("Kind"),
            r.Get<string>("Name"),
            r.GetNullableString("Code"),
            doc.RootElement.Clone(),
            r.Get<bool>("IsActive"),
            r.Get<string>("CreatedBy"),
            r.Get<DateTimeOffset>("CreatedAt"),
            r.Get<DateTimeOffset>("UpdatedAt"));
    }
}
