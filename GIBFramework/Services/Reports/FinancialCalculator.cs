namespace GIBFramework.Services.Reports;

public sealed record ProfitAndLossInput(
    decimal GrossSalesExclVat,
    decimal SalesReturnsExclVat,
    decimal OutputVatGross,
    decimal SalesReturnVat,
    decimal CostOfGoodsSold,
    int ActiveOrderCount,
    int MissingCostOrderCount,
    decimal MarketplaceCommissions,
    decimal ShippingExpenses,
    decimal OtherOperatingExpenses,
    decimal OtherOperatingIncome);

public sealed record ProfitAndLossSummary(
    decimal GrossSalesExclVat,
    decimal SalesReturnsExclVat,
    decimal NetSalesRevenue,
    decimal CostOfGoodsSold,
    decimal GrossProfit,
    decimal? GrossMarginPercent,
    decimal MarketplaceCommissions,
    decimal ShippingExpenses,
    decimal OtherOperatingExpenses,
    decimal OtherOperatingIncome,
    decimal OperatingProfit,
    decimal? NetMarginPercent,
    decimal NetVatLiability,
    int MissingCostOrderCount,
    IReadOnlyList<string> Warnings);

public static class FinancialCalculator
{
    public static decimal RoundMoney(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal ConvertToTry(decimal amount, string? currency, decimal? exchangeRate)
    {
        if (string.IsNullOrWhiteSpace(currency) || string.Equals(currency.Trim(), "TRY", StringComparison.OrdinalIgnoreCase))
            return RoundMoney(amount);

        var rate = exchangeRate is > 0m ? exchangeRate.Value : 1m;
        return RoundMoney(amount * rate);
    }

    public static decimal InvoiceSign(string? typeCode) =>
        string.Equals(typeCode?.Trim(), "IADE", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;

    public static decimal SignedTryAmount(decimal amount, string? typeCode, string? currency, decimal? exchangeRate) =>
        RoundMoney(InvoiceSign(typeCode) * ConvertToTry(amount, currency, exchangeRate));

    public static (decimal NetAmount, decimal VatAmount) SplitVatInclusive(decimal grossInclVat, decimal vatRate)
    {
        if (grossInclVat <= 0m || vatRate <= 0m)
            return (RoundMoney(Math.Max(0m, grossInclVat)), 0m);

        var divisor = 1m + (vatRate / 100m);
        var net = RoundMoney(grossInclVat / divisor);
        var vat = RoundMoney(grossInclVat - net);
        return (net, vat);
    }

    public static ProfitAndLossSummary CalculateProfitAndLoss(ProfitAndLossInput input)
    {
        var grossSales = RoundMoney(Math.Max(0m, input.GrossSalesExclVat));
        var returns = RoundMoney(Math.Max(0m, input.SalesReturnsExclVat));
        var netRevenue = RoundMoney(grossSales - returns);

        var cogs = RoundMoney(Math.Max(0m, input.CostOfGoodsSold));
        var grossProfit = RoundMoney(netRevenue - cogs);

        var commissions = RoundMoney(Math.Max(0m, input.MarketplaceCommissions));
        var shipping = RoundMoney(Math.Max(0m, input.ShippingExpenses));
        var otherExp = RoundMoney(Math.Max(0m, input.OtherOperatingExpenses));
        var otherInc = RoundMoney(Math.Max(0m, input.OtherOperatingIncome));

        var operatingProfit = RoundMoney(grossProfit - commissions - shipping - otherExp + otherInc);
        var netVat = RoundMoney(input.OutputVatGross - input.SalesReturnVat);

        decimal? grossMargin = netRevenue > 0m
            ? RoundMoney((grossProfit / netRevenue) * 100m)
            : null;
        decimal? netMargin = netRevenue > 0m
            ? RoundMoney((operatingProfit / netRevenue) * 100m)
            : null;

        var warnings = new List<string>();
        if (input.MissingCostOrderCount > 0)
        {
            warnings.Add($"{input.MissingCostOrderCount} aktif siparişte ürün birim maliyeti girilmemiş; brüt/net kâr gerçek maliyetten yüksek görünebilir.");
        }
        if (netRevenue < 0m)
        {
            warnings.Add("Dönem içindeki iade tutarı brüt satış tutarını aştığı için net satış geliri negatiftir; kâr marjı hesaplanmadı.");
        }

        return new ProfitAndLossSummary(
            GrossSalesExclVat: grossSales,
            SalesReturnsExclVat: returns,
            NetSalesRevenue: netRevenue,
            CostOfGoodsSold: cogs,
            GrossProfit: grossProfit,
            GrossMarginPercent: grossMargin,
            MarketplaceCommissions: commissions,
            ShippingExpenses: shipping,
            OtherOperatingExpenses: otherExp,
            OtherOperatingIncome: otherInc,
            OperatingProfit: operatingProfit,
            NetMarginPercent: netMargin,
            NetVatLiability: netVat,
            MissingCostOrderCount: input.MissingCostOrderCount,
            Warnings: warnings);
    }
}
