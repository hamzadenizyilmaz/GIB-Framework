using GIBFramework.Base.Extensions;
using GIBFramework.DAL;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Services.Reports;

public sealed record ReportCard(string Label, string Value, string Tone = "primary");

public sealed record ReportResult(
    string Key,
    string Title,
    string Subtitle,
    IReadOnlyList<ReportCard> Cards,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows);

public sealed class ReportService(SqlConnectionFactory connections)
{

    private const string SignedFactorSql = "(CASE WHEN TypeCode = 'IADE' THEN CAST(-1.0 AS decimal(18,6)) ELSE CAST(1.0 AS decimal(18,6)) END)";
    private const string FxFactorSql = "(CASE WHEN Currency = 'TRY' THEN CAST(1.0 AS decimal(18,6)) ELSE ISNULL(NULLIF(TRY_CAST(JSON_VALUE(ContentJson, '$.exchangeRate') AS decimal(18,6)), 0), CAST(1.0 AS decimal(18,6))) END)";
    private const string SignedFxSql = $"({SignedFactorSql} * {FxFactorSql})";
    private const string InvSignedFxSql = "(CASE WHEN i.TypeCode = 'IADE' THEN CAST(-1.0 AS decimal(18,6)) ELSE CAST(1.0 AS decimal(18,6)) END * CASE WHEN i.Currency = 'TRY' THEN CAST(1.0 AS decimal(18,6)) ELSE ISNULL(NULLIF(TRY_CAST(JSON_VALUE(i.ContentJson, '$.exchangeRate') AS decimal(18,6)), 0), CAST(1.0 AS decimal(18,6))) END)";
    private const string CargoEffectiveCostSql = "COALESCE(ActualCost, ConfirmedPrice, QuotedPrice, 0)";
    private const string ActiveCargoFilterSql = "Status NOT IN (N'İptal Edildi', N'Taslak')";

    private static DateTimeOffset? DayBoundary(DateOnly? value, bool exclusive = false)
    {
        if (value is not { } day || (exclusive && day == DateOnly.MaxValue)) return null;
        if (exclusive) day = day.AddDays(1);
        if (day == DateOnly.MinValue) return DateTimeOffset.MinValue;
        return new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(3));
    }

    public async Task<ReportResult> BuildAsync(Guid tenantId, string key, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var k = (key ?? "summary").Trim().ToLowerInvariant();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);

        return k switch
        {
            "sales-products" or "top-products" or "least-products" or "sales-categories" => await ProductSalesAsync(conn, tenantId, k, from, to, ct),
            "sales-stores" or "sales-regions" => await SalesChannelRegionAsync(conn, tenantId, k, from, to, ct),
            "finance-cashflow" or "finance-pnl" or "finance-vat" or "finance-commissions" or "finance-settlements" or "finance-payments" or "finance-trial-balance"
                => await FinanceReportAsync(conn, tenantId, k, from, to, ct),
            "stock-current" or "stock-critical" or "stock-movements" or "stock-valuation" or "stock-warehouse" or "stock-dead"
                => await StockReportAsync(conn, tenantId, k, ct),
            "ops-orders" or "ops-returns" or "ops-uninvoiced" or "ops-cargo" or "ops-cargo-cost" or "ops-delivery"
                => await OrdersCargoReportAsync(conn, tenantId, k, from, to, ct),
            "crm-customers" or "crm-ledger" => await CustomerReportAsync(conn, tenantId, k, ct),
            "inv-buysell" or "inv-edoc" or "inv-cancelled" or "inv-failed" => await InvoiceReportAsync(conn, tenantId, k, from, to, ct),
            "mgmt-templates" or "mgmt-requested" or "mgmt-history" => await ReportManagementAsync(conn, tenantId, k, from, to, ct),
            "executive" or "mgmt-patron" or "summary" or _ => await PatronSummaryAsync(conn, tenantId, k, from, to, ct),
        };
    }

    private static async Task<ReportResult> PatronSummaryAsync(SqlConnection conn, Guid tenantId, string key, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var invCount = 0; var invTotal = 0m; var ordCount = 0; var orderVolumes = new List<string>(); var cargoCount = 0; var cargoCost = 0m;
        var fromDt = DayBoundary(from);
        var toDt = DayBoundary(to, true);

        await using (var cmd = conn.Command($"""
            SELECT
                (SELECT COUNT(*) FROM dbo.Invoices WHERE TenantId = @t AND Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted') AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)),
                (SELECT ISNULL(SUM(ROUND(PayableAmount * {SignedFxSql}, 2)), 0) FROM dbo.Invoices WHERE TenantId = @t AND Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted') AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)),
                (SELECT COUNT(*) FROM dbo.CargoShipments WHERE TenantId = @t AND {ActiveCargoFilterSql} AND (@fd IS NULL OR CreatedAt >= @fd) AND (@td IS NULL OR CreatedAt < @td)),
                (SELECT ISNULL(SUM({CargoEffectiveCostSql}), 0) FROM dbo.CargoShipments WHERE TenantId = @t AND {ActiveCargoFilterSql} AND (@fd IS NULL OR CreatedAt >= @fd) AND (@td IS NULL OR CreatedAt < @td));
            """))
        {
            cmd.With("@t", tenantId).With("@f", from).With("@to", to).With("@fd", fromDt).With("@td", toDt);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                invCount = r.GetInt32(0); invTotal = r.GetDecimal(1);
                cargoCount = r.GetInt32(2); cargoCost = r.GetDecimal(3);
            }
        }
        await using (var byCurrency = conn.Command("""
            SELECT Currency, COUNT(*), SUM(PayableAmount - RefundAmount)
            FROM dbo.Orders WHERE TenantId = @t AND Status NOT IN ('Cancelled', 'Returned')
              AND (@fd IS NULL OR OrderedAt >= @fd) AND (@td IS NULL OR OrderedAt < @td)
            GROUP BY Currency ORDER BY Currency
            """))
        {
            byCurrency.With("@t", tenantId).With("@fd", fromDt).With("@td", toDt);
            await using var reader = await byCurrency.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                ordCount += reader.GetInt32(1);
                orderVolumes.Add($"{reader.GetDecimal(2):N2} {reader.GetString(0)}");
            }
        }

        var rows = new List<IReadOnlyList<object?>>();
        await using (var monthly = conn.Command($"""
            SELECT FORMAT(IssueDate, 'yyyy-MM') AS Period, DocumentType, TypeCode, COUNT(*) AS Cnt,
                   ISNULL(SUM(ROUND(PayableAmount * {SignedFxSql}, 2)), 0) AS TotalTry
            FROM dbo.Invoices
            WHERE TenantId = @t AND Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted')
              AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)
            GROUP BY FORMAT(IssueDate, 'yyyy-MM'), DocumentType, TypeCode
            ORDER BY Period DESC, DocumentType
            """))
        {
            monthly.With("@t", tenantId).With("@f", from).With("@to", to);
            await using var r = await monthly.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) rows.Add([r.GetNullableString(0) ?? "-", r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetDecimal(4)]);
        }

        var isExec = key is "executive" or "mgmt-patron";
        return new ReportResult(
            key,
            isExec ? "Patron Raporu (Yönetici Özeti)" : "Genel Rapor Özeti",
            "İade faturaları düşülmüş, kur dönüşümlü net fatura cirosu, aktif sipariş hacmi ve iptalsiz kargo maliyetleri",
            [
                new("Geçerli Fatura", $"{invCount} adet", "primary"),
                new("Net Fatura Cirosu (TRY)", $"{invTotal:N2} TL", "success"),
                new("Net Sipariş Hacmi", $"{ordCount} adet · {(orderVolumes.Count == 0 ? "—" : string.Join(" / ", orderVolumes))}", "info"),
                new("Aktif Kargo & Maliyet", $"{cargoCount} ({cargoCost:N2} TL)", "warning"),
            ],
            ["Dönem", "Belge Türü", "Fatura Tipi", "Adet", "Net Tutar (TRY)"],
            rows);
    }

    private static async Task<ReportResult> ProductSalesAsync(SqlConnection conn, Guid tenantId, string key, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var orderDir = key == "least-products" ? "ASC" : "DESC";
        var rows = new List<IReadOnlyList<object?>>();
        await using var cmd = conn.Command($"""
            SELECT ISNULL(JSON_VALUE(l.value, '$.productCode'), '-') AS Code,
                   ISNULL(JSON_VALUE(l.value, '$.name'), 'Kalem') AS Name,
                   ISNULL(SUM(TRY_CAST(JSON_VALUE(l.value, '$.quantity') AS decimal(28,8)) * CASE WHEN i.TypeCode = 'IADE' THEN -1.0 ELSE 1.0 END), 0) AS Qty,
                   ISNULL(SUM(ROUND(TRY_CAST(JSON_VALUE(l.value, '$.lineExtensionAmount') AS decimal(18,2)) * {InvSignedFxSql}, 2)), 0) AS NetTotal,
                   ISNULL(SUM(ROUND(TRY_CAST(JSON_VALUE(l.value, '$.vatAmount') AS decimal(18,2)) * {InvSignedFxSql}, 2)), 0) AS VatTotal
            FROM dbo.Invoices i
            CROSS APPLY OPENJSON(i.ContentJson, '$.lines') l
            WHERE i.TenantId = @t AND i.Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted')
              AND (@f IS NULL OR i.IssueDate >= @f) AND (@to IS NULL OR i.IssueDate <= @to)
            GROUP BY JSON_VALUE(l.value, '$.productCode'), JSON_VALUE(l.value, '$.name')
            ORDER BY Qty {orderDir}
            """);
        cmd.With("@t", tenantId).With("@f", from).With("@to", to);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) rows.Add([r.GetString(0), r.GetString(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4)]);

        var totalQty = rows.Sum(x => Convert.ToDecimal(x[2] ?? 0m));
        var totalNet = rows.Sum(x => Convert.ToDecimal(x[3] ?? 0m));
        var title = key switch
        {
            "top-products" => "En Çok Satılan Ürünler",
            "least-products" => "En Az Satılan Ürünler",
            "sales-categories" => "Kategori Bazlı Satışlar",
            _ => "Ürün Satış Analizi",
        };
        return new ReportResult(key, title, "İadeler düşülmüş ve TRY kur dönüşümlü net faturalı ürün satış performansı",
            [new("Çeşit", $"{rows.Count} ürün", "primary"), new("Net Miktar", $"{totalQty:0.########}", "info"), new("Net Satış (TRY)", $"{totalNet:N2} TL", "success")],
            ["Ürün Kodu", "Mal / Hizmet", "Net Miktar", "Net Tutar (TRY)", "Net KDV (TRY)"],
            rows);
    }

    private static async Task<ReportResult> SalesChannelRegionAsync(SqlConnection conn, Guid tenantId, string key, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var rows = new List<IReadOnlyList<object?>>();
        var fromDt = DayBoundary(from);
        var toDt = DayBoundary(to, true);

        if (key == "sales-regions")
        {
            await using var cmd = conn.Command($"""
                SELECT ISNULL(NULLIF(JSON_VALUE(ContentJson, '$.customer.city'), ''), 'Belirtilmedi') AS Region,
                       COUNT(*) AS Cnt,
                       ISNULL(SUM(ROUND(PayableAmount * {SignedFxSql}, 2)), 0) AS Total
                FROM dbo.Invoices
                WHERE TenantId = @t AND Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted')
                  AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)
                GROUP BY ISNULL(NULLIF(JSON_VALUE(ContentJson, '$.customer.city'), ''), 'Belirtilmedi')
                ORDER BY Total DESC
                """);
            cmd.With("@t", tenantId).With("@f", from).With("@to", to);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) rows.Add([r.GetString(0), r.GetInt32(1), r.GetDecimal(2)]);
            return new ReportResult(key, "Bölgesel Satış Analizi", "İl bazlı iade düşülmüş, kur dönüşümlü net ciro dağılımı",
                [new("İl / Bölge", $"{rows.Count} bölge", "primary")],
                ["Şehir / Bölge", "Fatura Sayısı", "Net Toplam (TRY)"], rows);
        }

        await using var ocmd = conn.Command("""
            SELECT Channel, ISNULL(StoreName, 'Merkez') AS Store, COUNT(*) AS Cnt,
                   ISNULL(SUM(PayableAmount - RefundAmount), 0) AS Total, Currency
            FROM dbo.Orders
            WHERE TenantId = @t AND Status NOT IN ('Cancelled', 'Returned')
              AND (@fd IS NULL OR OrderedAt >= @fd) AND (@td IS NULL OR OrderedAt < @td)
            GROUP BY Channel, StoreName, Currency ORDER BY Currency, Total DESC
            """);
        ocmd.With("@t", tenantId).With("@fd", fromDt).With("@td", toDt);
        await using var or = await ocmd.ExecuteReaderAsync(ct);
        while (await or.ReadAsync(ct)) rows.Add([or.GetString(0), or.GetString(1), or.GetInt32(2), or.GetDecimal(3), or.GetString(4)]);
        return new ReportResult(key, "Mağaza ve Kanal İstatistikleri", "İptal ve iadeler hariç satış kanalı ve mağaza dağılımı",
            [new("Aktif Kanal", $"{rows.Select(row => row[0]).Distinct().Count()} kanal", "primary")],
            ["Kanal", "Mağaza", "Aktif Sipariş", "Net Toplam", "Para Birimi"], rows);
    }

    private static async Task<ReportResult> FinanceReportAsync(SqlConnection conn, Guid tenantId, string key, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var rows = new List<IReadOnlyList<object?>>();
        var fromDt = DayBoundary(from);
        var toDt = DayBoundary(to, true);

        if (key == "finance-vat")
        {
            await using var cmd = conn.Command($"""
                SELECT IssueDate, ISNULL(DocumentNumber, DraftNumber), TypeCode, Status,
                       ROUND(ISNULL(TRY_CAST(JSON_VALUE(ContentJson, '$.totals.taxExclusiveAmount') AS decimal(18,2)), 0) * {SignedFxSql}, 2) AS Matrah,
                       ROUND(ISNULL(TRY_CAST(JSON_VALUE(ContentJson, '$.totals.vatTotal') AS decimal(18,2)), 0) * {SignedFxSql}, 2) AS Kdv,
                       ROUND(PayableAmount * {SignedFxSql}, 2) AS PayableTry
                FROM dbo.Invoices
                WHERE TenantId = @t AND Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted')
                  AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)
                ORDER BY IssueDate DESC
                """);
            cmd.With("@t", tenantId).With("@f", from).With("@to", to);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) rows.Add([DateOnly.FromDateTime(r.GetDateTime(0)), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6)]);
            var baseSum = FinancialCalculator.RoundMoney(rows.Sum(x => Convert.ToDecimal(x[4] ?? 0m)));
            var vatSum = FinancialCalculator.RoundMoney(rows.Sum(x => Convert.ToDecimal(x[5] ?? 0m)));
            var returnVat = FinancialCalculator.RoundMoney(rows.Where(x => string.Equals(x[2]?.ToString(), "IADE", StringComparison.OrdinalIgnoreCase)).Sum(x => Math.Abs(Convert.ToDecimal(x[5] ?? 0m))));
            return new ReportResult(key, "KDV Raporu", "Dönemsel KDV matrah, iade KDV mahsubu ve net KDV dökümü (TRY)",
                [
                    new("Net Matrah (TRY)", $"{baseSum:N2} TL", "primary"),
                    new("Net KDV Yükümlülüğü", $"{vatSum:N2} TL", "warning"),
                    new("İade KDV Mahsubu", $"{returnVat:N2} TL", "info"),
                ],
                ["Tarih", "Belge No", "Tip", "Durum", "Net Matrah (TRY)", "Net KDV (TRY)", "Genel Toplam (TRY)"], rows);
        }

        if (key == "finance-payments")
        {
            await using var pcmd = conn.Command("""
                SELECT ISNULL(PaymentMethod, 'Belirtilmedi'), ISNULL(PaymentStatus, 'Paid'), COUNT(*),
                       ISNULL(SUM(PayableAmount - RefundAmount), 0), Currency
                FROM dbo.Orders
                WHERE TenantId = @t AND Status NOT IN ('Cancelled')
                  AND (@fd IS NULL OR OrderedAt >= @fd) AND (@td IS NULL OR OrderedAt < @td)
                GROUP BY PaymentMethod, PaymentStatus, Currency
                ORDER BY Currency, SUM(PayableAmount - RefundAmount) DESC
                """);
            pcmd.With("@t", tenantId).With("@fd", fromDt).With("@td", toDt);
            await using var r = await pcmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) rows.Add([r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetDecimal(3), r.GetString(4)]);
            return new ReportResult(key, "Ödeme Yöntemi Analizi", "İadeler düşülmüş tahsilat kanallarına ve ödeme durumuna göre dağılım",
                [new("Ödeme Kanalı", $"{rows.Select(row => row[0]).Distinct().Count()} yöntem", "primary")],
                ["Ödeme Yöntemi", "Ödeme Durumu", "İşlem Adedi", "Net Toplam", "Para Birimi"], rows);
        }

        if (key is "finance-commissions" or "finance-settlements")
        {
            await using var ccmd = conn.Command("""
                SELECT Channel, ISNULL(StoreName, 'Merkez'), COUNT(*),
                       ISNULL(SUM(PayableAmount), 0),
                       ISNULL(SUM(RefundAmount), 0),
                       ISNULL(SUM(CommissionTotal), 0),
                       ISNULL(SUM(ShippingCost), 0),
                       ISNULL(SUM(PayableAmount - RefundAmount - CommissionTotal - ShippingCost), 0), Currency
                FROM dbo.Orders
                WHERE TenantId = @t AND Status NOT IN ('Cancelled')
                  AND (@fd IS NULL OR OrderedAt >= @fd) AND (@td IS NULL OR OrderedAt < @td)
                GROUP BY Channel, StoreName, Currency
                ORDER BY Currency, SUM(PayableAmount) DESC
                """);
            ccmd.With("@t", tenantId).With("@fd", fromDt).With("@td", toDt);
            await using var r = await ccmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) rows.Add([r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7), r.GetString(8)]);
            string Totals(int index) => rows.Count == 0 ? "—" : string.Join(" / ",
                rows.GroupBy(row => (string)row[8]!).Select(group =>
                    $"{FinancialCalculator.RoundMoney(group.Sum(row => (decimal)row[index]!)):N2} {group.Key}"));
            return new ReportResult(key,
                key == "finance-commissions" ? "Komisyon Raporu" : "Hakediş ve Mutabakat Raporu",
                "Satış kanalı bazlı brüt ciro, iadeler, komisyon kesintileri, kargo ve net hakediş",
                [new("Toplam Komisyon", Totals(5), "warning"), new("Net Hakediş", Totals(7), "success")],
                ["Kanal", "Mağaza", "Sipariş", "Brüt Tutar", "İade", "Komisyon", "Kargo", "Net Hakediş", "Para Birimi"], rows);
        }

        if (key == "finance-pnl")
        {
            decimal grossSales = 0m, salesReturns = 0m, vatGross = 0m, vatReturns = 0m;
            decimal cogs = 0m, commissions = 0m, cargoExp = 0m, otherExp = 0m, otherInc = 0m;
            int activeOrderCount = 0, missingCostOrders = 0;

            await using (var kcmd = conn.Command($"""
                SELECT
                    (SELECT ISNULL(SUM(ROUND(ISNULL(TRY_CAST(JSON_VALUE(ContentJson, '$.totals.taxExclusiveAmount') AS decimal(18,2)), 0) * {FxFactorSql}, 2)), 0)
                     FROM dbo.Invoices WHERE TenantId = @t AND Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted') AND TypeCode <> 'IADE' AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)),
                    (SELECT ISNULL(SUM(ROUND(ISNULL(TRY_CAST(JSON_VALUE(ContentJson, '$.totals.taxExclusiveAmount') AS decimal(18,2)), 0) * {FxFactorSql}, 2)), 0)
                     FROM dbo.Invoices WHERE TenantId = @t AND Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted') AND TypeCode = 'IADE' AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)),
                    (SELECT ISNULL(SUM(ROUND(ISNULL(TRY_CAST(JSON_VALUE(ContentJson, '$.totals.vatTotal') AS decimal(18,2)), 0) * {FxFactorSql}, 2)), 0)
                     FROM dbo.Invoices WHERE TenantId = @t AND Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted') AND TypeCode <> 'IADE' AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)),
                    (SELECT ISNULL(SUM(ROUND(ISNULL(TRY_CAST(JSON_VALUE(ContentJson, '$.totals.vatTotal') AS decimal(18,2)), 0) * {FxFactorSql}, 2)), 0)
                     FROM dbo.Invoices WHERE TenantId = @t AND Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted') AND TypeCode = 'IADE' AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)),
                    (SELECT ISNULL(SUM(CostTotal), 0) FROM dbo.Orders WHERE TenantId = @t AND Status NOT IN ('Cancelled', 'Returned') AND (@fd IS NULL OR OrderedAt >= @fd) AND (@td IS NULL OR OrderedAt < @td)),
                    (SELECT COUNT(*) FROM dbo.Orders WHERE TenantId = @t AND Status NOT IN ('Cancelled', 'Returned') AND (@fd IS NULL OR OrderedAt >= @fd) AND (@td IS NULL OR OrderedAt < @td)),
                    (SELECT COUNT(*) FROM dbo.Orders WHERE TenantId = @t AND Status NOT IN ('Cancelled', 'Returned') AND CostTotal <= 0 AND (@fd IS NULL OR OrderedAt >= @fd) AND (@td IS NULL OR OrderedAt < @td)),
                    (SELECT ISNULL(SUM(CommissionTotal), 0) FROM dbo.Orders WHERE TenantId = @t AND Status NOT IN ('Cancelled', 'Returned') AND (@fd IS NULL OR OrderedAt >= @fd) AND (@td IS NULL OR OrderedAt < @td)),
                    (SELECT ISNULL(SUM({CargoEffectiveCostSql}), 0) FROM dbo.CargoShipments WHERE TenantId = @t AND {ActiveCargoFilterSql} AND (@fd IS NULL OR CreatedAt >= @fd) AND (@td IS NULL OR CreatedAt < @td)),
                    (SELECT ISNULL(SUM(Debit), 0) FROM dbo.CustomerLedgerEntries WHERE TenantId = @t AND Kind NOT IN ('KargoGideri', 'KargoIptal', 'Tahsilat', 'Odeme') AND (@f IS NULL OR EntryDate >= @f) AND (@to IS NULL OR EntryDate <= @to)),
                    (SELECT ISNULL(SUM(Credit), 0) FROM dbo.CustomerLedgerEntries WHERE TenantId = @t AND Kind NOT IN ('KargoGideri', 'KargoIptal', 'Tahsilat', 'Odeme') AND (@f IS NULL OR EntryDate >= @f) AND (@to IS NULL OR EntryDate <= @to));
                """))
            {
                kcmd.With("@t", tenantId).With("@f", from).With("@to", to).With("@fd", fromDt).With("@td", toDt);
                await using var r = await kcmd.ExecuteReaderAsync(ct);
                if (await r.ReadAsync(ct))
                {
                    grossSales = r.GetDecimal(0);
                    salesReturns = r.GetDecimal(1);
                    vatGross = r.GetDecimal(2);
                    vatReturns = r.GetDecimal(3);
                    cogs = r.GetDecimal(4);
                    activeOrderCount = r.GetInt32(5);
                    missingCostOrders = r.GetInt32(6);
                    commissions = r.GetDecimal(7);
                    cargoExp = r.GetDecimal(8);
                    otherExp = r.GetDecimal(9);
                    otherInc = r.GetDecimal(10);
                }
            }

            var pnl = FinancialCalculator.CalculateProfitAndLoss(new ProfitAndLossInput(
                grossSales, salesReturns, vatGross, vatReturns, cogs, activeOrderCount, missingCostOrders,
                commissions, cargoExp, otherExp, otherInc));

            rows.Add(["Brüt Satış Hasılatı (KDV Hariç, TRY)", "Gelir", 0m, pnl.GrossSalesExclVat, "TRY"]);
            rows.Add(["Satış İadeleri (IADE Faturaları, KDV Hariç)", "İade İndirimi", pnl.SalesReturnsExclVat, 0m, "TRY"]);
            rows.Add(["Net Satış Geliri (Brüt Satış - İadeler)", "Ara Toplam", 0m, pnl.NetSalesRevenue, "TRY"]);
            rows.Add(["Satılan Malın Maliyeti (COGS)", "Maliyet", pnl.CostOfGoodsSold, 0m, "TRY"]);
            rows.Add(["Brüt Kâr", "Kârlılık", 0m, pnl.GrossProfit, pnl.GrossMarginPercent is { } gm ? $"%{gm:N2}" : "—"]);
            rows.Add(["Pazaryeri Komisyon Giderleri", "Faaliyet Gideri", pnl.MarketplaceCommissions, 0m, "TRY"]);
            rows.Add(["Kargo ve Lojistik Giderleri (İptal/Taslak Hariç)", "Faaliyet Gideri", pnl.ShippingExpenses, 0m, "TRY"]);
            rows.Add(["Diğer İşletme Giderleri (Cari Defter)", "Faaliyet Gideri", pnl.OtherOperatingExpenses, 0m, "TRY"]);
            if (pnl.OtherOperatingIncome > 0m)
                rows.Add(["Diğer İşletme Gelirleri (Cari Defter)", "Diğer Gelir", 0m, pnl.OtherOperatingIncome, "TRY"]);
            rows.Add(["Faaliyet / Net Kâr (KDV Hariç)", "Net Sonuç", pnl.OperatingProfit < 0 ? Math.Abs(pnl.OperatingProfit) : 0m, pnl.OperatingProfit >= 0 ? pnl.OperatingProfit : 0m, pnl.NetMarginPercent is { } nm ? $"%{nm:N2}" : "—"]);
            rows.Add(["Net Hesaplanan KDV Yükümlülüğü (Kâr Dışı Vergi)", "Bilgi / Vergi", pnl.NetVatLiability, 0m, "TRY"]);
            foreach (var warn in pnl.Warnings)
                rows.Add([$"UYARI: {warn}", "Veri Kalitesi", 0m, 0m, "Bilgi"]);

            var cards = new List<ReportCard>
            {
                new("Net Satış (KDV Hariç)", $"{pnl.NetSalesRevenue:N2} TL", "success"),
                new("Toplam Maliyet & Gider", $"{pnl.CostOfGoodsSold + pnl.MarketplaceCommissions + pnl.ShippingExpenses + pnl.OtherOperatingExpenses:N2} TL", "warning"),
                new("Net Kâr", $"{pnl.OperatingProfit:N2} TL" + (pnl.NetMarginPercent is { } pct ? $" (%{pct:N1})" : ""), pnl.OperatingProfit >= 0 ? "primary" : "danger"),
                new("Net KDV Yükü (Kâr Dışı)", $"{pnl.NetVatLiability:N2} TL", "info"),
            };

            return new ReportResult(key, "Kâr ve Zarar Analizi (P&L)",
                "Çift sayım korumalı, iade mahsuplu, KDV'den ayrıştırılmış merkezi kârlılık tablosu (TRY)",
                cards,
                ["Kalem", "Kategori", "Gider / İndirim (TRY)", "Gelir / Sonuç (TRY)", "Marj / Birim"],
                rows);
        }

        if (key == "finance-trial-balance")
        {
            await using var tb = conn.Command("""
                SELECT Kind, COUNT(*) AS Cnt, ISNULL(SUM(Debit), 0) AS Deb, ISNULL(SUM(Credit), 0) AS Cred,
                       ISNULL(SUM(Debit - Credit), 0) AS NetBal
                FROM dbo.CustomerLedgerEntries
                WHERE TenantId = @t AND (@f IS NULL OR EntryDate >= @f) AND (@to IS NULL OR EntryDate <= @to)
                GROUP BY Kind
                ORDER BY Kind
                """);
            tb.With("@t", tenantId).With("@f", from).With("@to", to);
            await using var r = await tb.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) rows.Add([r.GetString(0), r.GetInt32(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4)]);
            var sumDeb = FinancialCalculator.RoundMoney(rows.Sum(x => Convert.ToDecimal(x[2] ?? 0m)));
            var sumCred = FinancialCalculator.RoundMoney(rows.Sum(x => Convert.ToDecimal(x[3] ?? 0m)));
            return new ReportResult(key, "Muhasebe Hesap Özeti (Mizan Kontrolü)", "Cari ve gider defteri borç/alacak bakiye kontrolü",
                [
                    new("Toplam Borç", $"{sumDeb:N2} TL", "warning"),
                    new("Toplam Alacak", $"{sumCred:N2} TL", "success"),
                    new("Net Fark", $"{sumDeb - sumCred:N2} TL", "primary"),
                ],
                ["Hesap / Hareket Türü", "Kayıt Adedi", "Toplam Borç (TL)", "Toplam Alacak (TL)", "Net Bakiye (TL)"], rows);
        }

        await using var led = conn.Command("""
            SELECT EntryDate, CustomerTitle, Kind, Description, Debit, Credit, Currency
            FROM dbo.CustomerLedgerEntries
            WHERE TenantId = @t AND (@f IS NULL OR EntryDate >= @f) AND (@to IS NULL OR EntryDate <= @to)
            ORDER BY EntryDate DESC
            """);
        led.With("@t", tenantId).With("@f", from).With("@to", to);
        await using (var r = await led.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct)) rows.Add([DateOnly.FromDateTime(r.GetDateTime(0)), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetDecimal(5), r.GetString(6)]);
        }

        if (rows.Count == 0)
        {
            await using var inv = conn.Command($"""
                SELECT IssueDate, ISNULL(DocumentNumber, DraftNumber), ISNULL(JSON_VALUE(ContentJson, '$.customer.title'), CustomerTaxId),
                       TypeCode, ROUND(PayableAmount * {FxFactorSql}, 2), 'TRY'
                FROM dbo.Invoices
                WHERE TenantId = @t AND Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted')
                  AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)
                ORDER BY IssueDate DESC
                """);
            inv.With("@t", tenantId).With("@f", from).With("@to", to);
            await using var r2 = await inv.ExecuteReaderAsync(ct);
            while (await r2.ReadAsync(ct))
            {
                var isRet = string.Equals(r2.GetString(3), "IADE", StringComparison.OrdinalIgnoreCase);
                var amt = r2.GetDecimal(4);
                rows.Add([DateOnly.FromDateTime(r2.GetDateTime(0)), r2.GetNullableString(2) ?? "-", isRet ? "İade" : "Gelir", r2.GetNullableString(1) ?? "-", isRet ? amt : 0m, isRet ? 0m : amt, r2.GetString(5)]);
            }
        }

        var totDebit = FinancialCalculator.RoundMoney(rows.Sum(x => Convert.ToDecimal(x[4] ?? 0m)));
        var totCredit = FinancialCalculator.RoundMoney(rows.Sum(x => Convert.ToDecimal(x[5] ?? 0m)));
        return new ReportResult(key, "Nakit Akışı ve Finans Hareketleri", "Gelir, gider, tahsilat ve finans hareketleri",
            [
                new("Toplam Giriş / Alacak", $"{totCredit:N2} TL", "success"),
                new("Toplam Çıkış / Borç", $"{totDebit:N2} TL", "warning"),
                new("Net Akış", $"{totCredit - totDebit:N2} TL", totCredit >= totDebit ? "primary" : "danger"),
            ],
            ["Tarih", "Cari / Hesap", "Tür", "Açıklama", "Borç (Gider)", "Alacak (Gelir)", "Birim"], rows);
    }

    private static async Task<ReportResult> StockReportAsync(SqlConnection conn, Guid tenantId, string key, CancellationToken ct)
    {
        var rows = new List<IReadOnlyList<object?>>();

        if (key == "stock-movements")
        {
            await using var mov = conn.Command("""
                SELECT UpdatedAt, Name, ISNULL(Code, 'Stok'), ISNULL(JSON_VALUE(DataJson, '$.detail'), '-')
                FROM dbo.CatalogExtensions
                WHERE TenantId = @t AND Kind = 'StockMovement'
                ORDER BY UpdatedAt DESC
                """);
            mov.With("@t", tenantId);
            await using var mr = await mov.ExecuteReaderAsync(ct);
            while (await mr.ReadAsync(ct)) rows.Add([mr.GetDateTimeOffset(0), mr.GetString(1), mr.GetString(2), mr.GetString(3)]);
            return new ReportResult(key, "Stok Hareket Geçmişi", "Depo giriş/çıkış ve kayıtlı stok hareketleri",
                [new("Hareket Kaydı", $"{rows.Count} adet", "primary")],
                ["Tarih", "Ürün / Açıklama", "Tür", "Hareket Detayı"], rows);
        }

        if (key == "stock-valuation")
        {
            await using var vcmd = conn.Command("""
                SELECT ISNULL(p.Code, '-'), p.Name, p.UnitCode, p.UnitPrice, p.VatRate,
                       ROUND(p.UnitPrice * (1 + (p.VatRate / 100.0)), 2) AS InclVat, p.Currency
                FROM dbo.Products p WHERE p.TenantId = @t AND p.IsActive = 1 ORDER BY p.UnitPrice DESC
                """);
            vcmd.With("@t", tenantId);
            await using var vr = await vcmd.ExecuteReaderAsync(ct);
            while (await vr.ReadAsync(ct)) rows.Add([vr.GetString(0), vr.GetString(1), vr.GetString(2), vr.GetDecimal(3), vr.GetDecimal(4), vr.GetDecimal(5), vr.GetString(6)]);
            return new ReportResult(key, "Stok Değerleme Raporu", "KDV hariç ve KDV dahil katalog birim değerlemesi",
                [new("Aktif Kalem", $"{rows.Count} ürün", "success")],
                ["Kod", "Ürün / Hizmet", "Birim", "KDV Hariç Fiyat", "KDV %", "KDV Dahil Değer", "Birim"], rows);
        }

        if (key == "stock-warehouse")
        {
            await using var wcmd = conn.Command("""
                SELECT ISNULL(Code, 'Genel Depo'), Name, ISNULL(JSON_VALUE(DataJson, '$.detail'), '-'), UpdatedAt
                FROM dbo.CatalogExtensions WHERE TenantId = @t AND Kind IN ('StockMovement', 'ProductCategory') ORDER BY UpdatedAt DESC
                """);
            wcmd.With("@t", tenantId);
            await using var wr = await wcmd.ExecuteReaderAsync(ct);
            while (await wr.ReadAsync(ct)) rows.Add([wr.GetString(0), wr.GetString(1), wr.GetString(2), wr.GetDateTimeOffset(3)]);
            return new ReportResult(key, "Depo ve Kategori İstatistikleri", "Depo, stok hareketi ve kategori dağılımı",
                [new("Kayıt", $"{rows.Count} kalem", "primary")],
                ["Depo / Tür", "Ürün / Grup", "Detay", "Güncelleme"], rows);
        }

        if (key == "stock-dead")
        {
            await using var dcmd = conn.Command("""
                SELECT ISNULL(p.Code, '-'), p.Name, p.UnitCode, p.UnitPrice, p.Currency, p.UpdatedAt
                FROM dbo.Products p
                WHERE p.TenantId = @t AND p.IsActive = 1
                  AND NOT EXISTS (
                      SELECT 1 FROM dbo.Invoices i
                      CROSS APPLY OPENJSON(i.ContentJson, '$.lines') l
                      WHERE i.TenantId = @t AND i.Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted') AND i.TypeCode <> 'IADE'
                        AND i.IssueDate >= DATEADD(day, -90, CAST(GETUTCDATE() AS date))
                        AND (JSON_VALUE(l.value, '$.productCode') = p.Code OR JSON_VALUE(l.value, '$.name') = p.Name)
                  )
                ORDER BY p.UpdatedAt ASC
                """);
            dcmd.With("@t", tenantId);
            await using var dr = await dcmd.ExecuteReaderAsync(ct);
            while (await dr.ReadAsync(ct)) rows.Add([dr.GetString(0), dr.GetString(1), dr.GetString(2), dr.GetDecimal(3), dr.GetString(4), dr.GetDateTimeOffset(5)]);
            return new ReportResult(key, "Hareketsiz Ürünler (Son 90 Gün)", "Son 90 günde satış faturası kesilmemiş aktif ürünler",
                [new("Hareketsiz Ürün", $"{rows.Count} kalem", "warning")],
                ["Ürün Kodu", "Ürün Adı", "Birim", "Birim Fiyat", "Para Birimi", "Son Güncelleme"], rows);
        }

        var extra = key == "stock-critical" ? " AND (IsActive = 0 OR UnitPrice <= 0)" : string.Empty;
        await using var cmd = conn.Command($"""
            SELECT ISNULL(Code, '-'), Name, UnitCode, UnitPrice, VatRate, Currency, IsActive
            FROM dbo.Products WHERE TenantId = @t {extra} ORDER BY Name
            """);
        cmd.With("@t", tenantId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) rows.Add([r.GetString(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4), r.GetString(5), r.GetBoolean(6) ? "Aktif" : "Pasif"]);

        return new ReportResult(key, key == "stock-critical" ? "Kritik Stok / Pasif Ürün Raporu" : "Mevcut Stok ve Katalog Raporu",
            "Ürün kartları, birim fiyatlar ve durum özeti",
            [new("Kayıt Sayısı", $"{rows.Count} kalem", "primary")],
            ["Ürün Kodu", "Ürün / Hizmet Adı", "Birim", "Birim Fiyat", "KDV (%)", "Para Birimi", "Durum"], rows);
    }

    private static async Task<ReportResult> OrdersCargoReportAsync(SqlConnection conn, Guid tenantId, string key, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var rows = new List<IReadOnlyList<object?>>();
        var fromDt = DayBoundary(from);
        var toDt = DayBoundary(to, true);

        if (key is "ops-cargo" or "ops-cargo-cost" or "ops-delivery")
        {
            await using var cmd = conn.Command($"""
                SELECT ISNULL(TrackingNumber, '-'), CarrierName, ReceiverName, ReceiverCity, Desi,
                       {CargoEffectiveCostSql} AS EffectiveCost, Status, CreatedAt
                FROM dbo.CargoShipments
                WHERE TenantId = @t AND (@fd IS NULL OR CreatedAt >= @fd) AND (@td IS NULL OR CreatedAt < @td)
                ORDER BY CreatedAt DESC
                """);
            cmd.With("@t", tenantId).With("@fd", fromDt).With("@td", toDt);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) rows.Add([r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetDecimal(5), r.GetString(6), r.GetDateTimeOffset(7)]);

            var activeRows = rows.Where(x => x[6]?.ToString() is not ("İptal Edildi" or "Taslak")).ToList();
            var activeCost = FinancialCalculator.RoundMoney(activeRows.Sum(x => Convert.ToDecimal(x[5] ?? 0m)));
            var deliveredCount = rows.Count(x => x[6]?.ToString() == "Teslim Edildi");
            return new ReportResult(key, key == "ops-cargo-cost" ? "Kargo Maliyetleri" : key == "ops-delivery" ? "Teslimat Performansı" : "Kargo Gönderi Raporu",
                "Taşıyıcı bazlı desi, ücret ve teslimat performans analizi (iptal ve taslaklar maliyet toplamından hariçtir)",
                [
                    new("Aktif / Toplam Gönderi", $"{activeRows.Count} / {rows.Count}", "primary"),
                    new("Net Kargo Maliyeti", $"{activeCost:N2} TL", "warning"),
                    new("Teslim Edilen", $"{deliveredCount} adet", "success"),
                ],
                ["Takip No", "Kargo Firması", "Alıcı", "Şehir", "Desi", "Maliyet (TL)", "Durum", "Tarih"], rows);
        }

        var extraWhere = key == "ops-uninvoiced" ? " AND InvoiceId IS NULL AND Status NOT IN ('Cancelled')"
            : key == "ops-returns" ? " AND Status IN ('Cancelled', 'Returned', 'CancelRequested', 'ReturnRequested')"
            : string.Empty;
        await using var ocmd = conn.Command($"""
            SELECT OrderNumber, Channel, CustomerTitle, Status, InvoiceStatus, FulfillmentStatus, PayableAmount, Currency, OrderedAt
            FROM dbo.Orders
            WHERE TenantId = @t {extraWhere} AND (@fd IS NULL OR OrderedAt >= @fd) AND (@td IS NULL OR OrderedAt < @td)
            ORDER BY OrderedAt DESC
            """);
        ocmd.With("@t", tenantId).With("@fd", fromDt).With("@td", toDt);
        await using (var r = await ocmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
                rows.Add([r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetDecimal(6), r.GetString(7), r.GetDateTimeOffset(8)]);
        }

        return new ReportResult(key,
            key == "ops-uninvoiced" ? "Faturalanmamış Siparişler" : key == "ops-returns" ? "Sipariş İptal ve İade Raporu" : "Sipariş Durum Raporu",
            "Sipariş, faturalandırma ve sevkiyat uyumu",
            [new("Kayıt", $"{rows.Count} sipariş", "primary")],
            ["Sipariş No", "Kanal", "Müşteri", "Sipariş Durumu", "Fatura", "Kargo", "Tutar", "Birim", "Tarih"], rows);
    }

    private static async Task<ReportResult> CustomerReportAsync(SqlConnection conn, Guid tenantId, string key, CancellationToken ct)
    {
        var rows = new List<IReadOnlyList<object?>>();
        await using var cmd = conn.Command($"""
            SELECT c.TaxId, c.Title, ISNULL(c.ProvinceName, '-'), ISNULL(c.Email, '-'), ISNULL(c.Phone, '-'),
                   (SELECT COUNT(*) FROM dbo.Invoices i WHERE i.TenantId = @t AND i.CustomerTaxId = c.TaxId AND i.Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted')),
                   (SELECT ISNULL(SUM(ROUND(i.PayableAmount * {InvSignedFxSql}, 2)), 0) FROM dbo.Invoices i WHERE i.TenantId = @t AND i.CustomerTaxId = c.TaxId AND i.Status IN ('Sent', 'Acknowledged', 'Delivered', 'Accepted'))
            FROM dbo.Customers c WHERE c.TenantId = @t ORDER BY c.Title
            """);
        cmd.With("@t", tenantId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) rows.Add([r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5), r.GetDecimal(6)]);

        return new ReportResult(key, key == "crm-ledger" ? "Cari Hesap Raporu" : "Müşteri Analizi",
            "Cari kartlar ve müşteri bazlı iade düşülmüş net işlem hacmi (TRY)",
            [new("Toplam Cari", $"{rows.Count} firma", "primary")],
            ["VKN / TCKN", "Unvan", "Şehir", "E-posta", "Telefon", "Geçerli Belge", "Net Hacim (TRY)"], rows);
    }

    private static async Task<ReportResult> InvoiceReportAsync(SqlConnection conn, Guid tenantId, string key, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var rows = new List<IReadOnlyList<object?>>();
        var extra = key switch
        {
            "inv-cancelled" => " AND (Status IN ('Cancelled', 'Rejected', 'Objected') OR TypeCode = 'IADE')",
            "inv-failed" => " AND Status IN ('Failed', 'InDoubt')",
            _ => string.Empty,
        };
        await using var cmd = conn.Command($"""
            SELECT ISNULL(DocumentNumber, DraftNumber), DocumentType, Profile, TypeCode, Status, IssueDate,
                   CustomerTaxId, ISNULL(JSON_VALUE(ContentJson, '$.customer.title'), CustomerTaxId), PayableAmount, Currency
            FROM dbo.Invoices
            WHERE TenantId = @t {extra} AND (@f IS NULL OR IssueDate >= @f) AND (@to IS NULL OR IssueDate <= @to)
            ORDER BY IssueDate DESC
            """);
        cmd.With("@t", tenantId).With("@f", from).With("@to", to);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            rows.Add([r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), DateOnly.FromDateTime(r.GetDateTime(5)), r.GetString(6), r.GetString(7), r.GetDecimal(8), r.GetString(9)]);

        var title = key switch
        {
            "inv-buysell" => "Alış ve Satış Faturaları",
            "inv-edoc" => "E-Fatura ve E-Arşiv Raporu",
            "inv-cancelled" => "İptal ve İade Faturaları",
            _ => "Hatalı / İncelenmesi Gereken Faturalar",
        };
        return new ReportResult(key, title, "Resmi e-Belge işlem ve durum dökümü",
            [new("Toplam Belge", $"{rows.Count} adet", "primary")],
            ["Belge No", "Tür", "Senaryo", "Tip", "Durum", "Tarih", "VKN/TCKN", "Müşteri", "Tutar", "Birim"], rows);
    }

    private static async Task<ReportResult> ReportManagementAsync(SqlConnection conn, Guid tenantId, string key, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var rows = new List<IReadOnlyList<object?>>();
        if (key == "mgmt-templates")
        {
            await using var cmd = conn.Command("""
                SELECT Kind, Name, ISNULL(Code, '-'), IsActive, UpdatedAt
                FROM dbo.CatalogExtensions
                WHERE TenantId = @t AND Kind IN ('DocumentTemplate', 'OrderTemplate', 'ReportSchedule', 'XsltDesign')
                ORDER BY UpdatedAt DESC
                """);
            cmd.With("@t", tenantId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) rows.Add([r.GetString(0), r.GetString(1), r.GetString(2), r.GetBoolean(3) ? "Aktif" : "Pasif", r.GetDateTimeOffset(4)]);
            return new ReportResult(key, "Rapor ve Belge Şablon Ayarları", "Sistemdeki aktif rapor, XSLT ve belge şablonları",
                [new("Tanımlı Şablon", $"{rows.Count} adet", "primary")],
                ["Tür", "Şablon Adı", "Kod", "Durum", "Son Güncelleme"], rows);
        }

        var fromDt = DayBoundary(from);
        var toDt = DayBoundary(to, true);
        await using var acmd = conn.Command("""
            SELECT TOP (250) TimestampUtc, ISNULL(UserId, '-'), Action, EntityType, ISNULL(EntityId, '-'), Result, ISNULL(Ip, '-')
            FROM dbo.AuditEvents
            WHERE TenantId = @t
              AND (Action LIKE '%REPORT%' OR Action = 'USER_EXPORTED')
              AND (@fd IS NULL OR TimestampUtc >= @fd) AND (@td IS NULL OR TimestampUtc < @td)
            ORDER BY Sequence DESC
            """);
        acmd.With("@t", tenantId).With("@fd", fromDt).With("@td", toDt);
        await using var ar = await acmd.ExecuteReaderAsync(ct);
        while (await ar.ReadAsync(ct)) rows.Add([ar.GetDateTimeOffset(0), ar.GetString(1), ar.GetString(2), ar.GetString(3), ar.GetString(4), ar.GetString(5), ar.GetString(6)]);

        return new ReportResult(key,
            key == "mgmt-requested" ? "Talep Edilmiş Raporlar" : "Rapor İndirme ve Dışa Aktarım Geçmişi",
            "Kullanıcıların oluşturduğu, indirdiği ve talep ettiği rapor denetim kayıtları",
            [new("Kayıtlı Rapor İşlemi", $"{rows.Count} adet", "info")],
            ["Tarih", "Kullanıcı", "İşlem", "Modül", "Rapor / Kayıt", "Sonuç", "IP Adresi"], rows);
    }
}
