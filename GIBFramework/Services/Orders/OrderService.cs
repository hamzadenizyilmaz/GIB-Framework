using GIBFramework.Base.Extensions;
using GIBFramework.DAL;
using GIBFramework.DAL.Invoices;
using GIBFramework.Services.Cargo;
using GIBFramework.Services.Invoices;
using Microsoft.Data.SqlClient;

namespace GIBFramework.Services.Orders;

public sealed record OrderAddress(string? Title, string? City, string? District, string? Address, string? PostalCode, string? Country = "Türkiye");

public sealed record OrderItem(
    string? ProductCode,
    string Name,
    decimal Quantity,
    string UnitCode,
    decimal UnitPrice,
    decimal DiscountAmount,
    decimal VatRate,
    decimal UnitCost = 0m);

public sealed record OrderHistoryEntry(DateTimeOffset At, string Action, string Actor, string Description);

public sealed record OrderTotalsResult(
    decimal Subtotal,
    decimal TaxTotal,
    decimal DiscountTotal,
    decimal CostTotal,
    decimal PayableAmount,
    decimal NetProfit);

public sealed record OrderView(
    Guid Id,
    string OrderNumber,
    string? ExternalId,
    string Channel,
    string? StoreName,
    Guid? IntegrationId,
    string Status,
    string FulfillmentStatus,
    string InvoiceStatus,
    Guid? InvoiceId,
    Guid? CargoShipmentId,
    Guid? CustomerId,
    string? CustomerTaxId,
    string CustomerTitle,
    string? CustomerEmail,
    string? CustomerPhone,
    OrderAddress? ShippingAddress,
    OrderAddress? BillingAddress,
    string Currency,
    decimal Subtotal,
    decimal TaxTotal,
    decimal DiscountTotal,
    decimal ShippingCost,
    decimal CostTotal,
    decimal CommissionTotal,
    decimal RefundAmount,
    decimal PayableAmount,
    decimal NetProfit,
    string? PaymentMethod,
    string? PaymentStatus,
    IReadOnlyList<OrderItem> Items,
    IReadOnlyList<OrderHistoryEntry> History,
    string? Notes,
    DateTimeOffset OrderedAt,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CreateOrderRequest(
    string? OrderNumber,
    string? Channel,
    string? StoreName,
    string CustomerTitle,
    string? CustomerTaxId,
    string? CustomerEmail,
    string? CustomerPhone,
    OrderAddress? ShippingAddress,
    OrderAddress? BillingAddress,
    string Currency,
    decimal ShippingCost,
    IReadOnlyList<OrderItem> Items,
    string? Notes,
    string? PaymentMethod = null,
    string? PaymentStatus = null,
    decimal CostTotal = 0m,
    decimal CommissionTotal = 0m);

public sealed class OrderService(
    SqlConnectionFactory connections,
    InvoiceService invoiceService,
    CargoService cargoService,
    DAL.Messaging.IntegrationRepository integrationOrders,
    IClock clock)
{
    public static OrderTotalsResult CalculateTotals(
        IReadOnlyList<OrderItem> items,
        decimal shippingCost,
        decimal explicitCostTotal,
        decimal commissionTotal,
        decimal refundAmount)
    {
        decimal sub = 0, disc = 0, tax = 0, itemCost = 0;
        foreach (var item in items)
        {
            if (item.Quantity is <= 0 or > 999999999m || item.UnitPrice is < 0 or > 999999999999m
                || item.UnitCost is < 0 or > 999999999999m || item.VatRate is < 0 or > 100)
                throw new ValidationFailedException("ORDER_LINE", "Miktar, oran veya fiyat geçersiz.", []);
            var qty = item.Quantity;
            var lineGross = Tax.TaxEngine.Round(qty * item.UnitPrice);
            if (item.DiscountAmount < 0 || item.DiscountAmount > lineGross || item.DiscountAmount != Tax.TaxEngine.Round(item.DiscountAmount))
                throw new ValidationFailedException("ORDER_DISCOUNT", "Geçersiz iskonto.", []);
            var lineDisc = Math.Clamp(item.DiscountAmount, 0m, lineGross);
            var lineNet = Math.Max(0m, lineGross - lineDisc);
            sub += lineGross;
            disc += lineDisc;
            itemCost += qty * Math.Max(0m, item.UnitCost);
            tax += decimal.Round(lineNet * (Math.Max(0m, item.VatRate) / 100m), 2, MidpointRounding.AwayFromZero);
        }

        if (sub + tax >= 1_000_000_000_000_000m || itemCost >= 1_000_000_000_000_000m
            || shippingCost is < 0 or >= 1_000_000_000_000_000m || commissionTotal is < 0 or >= 1_000_000_000_000_000m
            || explicitCostTotal is < 0 or >= 1_000_000_000_000_000m)
            throw new ValidationFailedException("ORDER_RANGE", "Sipariş tutarı kayıt sınırını aşıyor.", []);
        var ship = Tax.TaxEngine.Round(shippingCost);
        var cost = explicitCostTotal > 0 ? explicitCostTotal : itemCost;
        var netExclTax = decimal.Round(sub - disc, 2, MidpointRounding.AwayFromZero);
        var payable = decimal.Round(netExclTax + tax + ship, 2, MidpointRounding.AwayFromZero);
        var profit = decimal.Round(netExclTax - cost - Math.Max(0m, commissionTotal) - NetRefund(refundAmount, payable, netExclTax), 2, MidpointRounding.AwayFromZero);
        return new OrderTotalsResult(decimal.Round(sub, 2), decimal.Round(tax, 2), decimal.Round(disc, 2), decimal.Round(cost, 2), payable, profit);
    }

    private static decimal NetRefund(decimal refund, decimal payable, decimal net)
        => refund <= 0 || payable <= 0 ? 0m
            : refund >= payable ? net : decimal.Round(net * refund / payable, 2, MidpointRounding.AwayFromZero);

    public async Task<IReadOnlyList<OrderView>> ListAsync(
        Guid tenantId,
        string? status,
        string? invoiceStatus,
        string? fulfillmentStatus,
        string? channel,
        string? q,
        DateTimeOffset? from,
        DateTimeOffset? until,
        CancellationToken ct,
        bool foreignOnly = false, int limit = 300)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT TOP (@limit) * FROM dbo.Orders
            WHERE TenantId = @t
              AND (@s IS NULL OR Status = @s)
              AND (@is IS NULL OR InvoiceStatus = @is)
              AND (@fs IS NULL OR FulfillmentStatus = @fs)
              AND (@ch IS NULL OR Channel = @ch)
              AND (@for = 0 OR Currency <> 'TRY' OR (ISNULL(JSON_VALUE(ShippingAddressJson, '$.country'), N'Türkiye') NOT IN (N'Türkiye', N'TR', N'Turkey')))
              AND (@from IS NULL OR OrderedAt >= @from)
              AND (@until IS NULL OR OrderedAt <= @until)
              AND (@q IS NULL OR OrderNumber LIKE @q OR CustomerTitle LIKE @q OR CustomerTaxId LIKE @q OR StoreName LIKE @q)
            ORDER BY OrderedAt DESC, Id DESC
            """);
        cmd.With("@t", tenantId)
            .With("@s", NullIfEmpty(status))
            .With("@is", NullIfEmpty(invoiceStatus))
            .With("@fs", NullIfEmpty(fulfillmentStatus))
            .With("@ch", NullIfEmpty(channel))
            .With("@for", foreignOnly).With("@limit", limit)
            .With("@from", from)
            .With("@until", until)
            .With("@q", SqlExtensions.LikePattern(q));

        var list = new List<OrderView>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(Read(r));
        return list;
    }

    public async Task<OrderView> GetAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("SELECT * FROM dbo.Orders WHERE Id = @id AND TenantId = @t");
        cmd.With("@id", id).With("@t", tenantId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new NotFoundException("Sipariş bulunamadı.");
        return Read(r);
    }

    public async Task<OrderView> CreateAsync(Guid tenantId, CreateOrderRequest req, string actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (string.IsNullOrWhiteSpace(req.CustomerTitle))
            throw new ValidationFailedException("ORDER_CUSTOMER", "Müşteri adı/unvanı zorunludur.", []);
        if (req.Items is not { Count: > 0 })
            throw new ValidationFailedException("ORDER_ITEMS", "En az bir sipariş kalemi ekleyin.", []);

        var now = clock.UtcNow;
        var id = Guid.CreateVersion7(now);
        var orderNo = string.IsNullOrWhiteSpace(req.OrderNumber) ? $"SIP-{TurkeyTime.ToTurkey(now):yyyyMMdd}-{Random.Shared.Next(1000, 9999)}" : req.OrderNumber.Trim();
        var totals = CalculateTotals(req.Items, req.ShippingCost, req.CostTotal, req.CommissionTotal, 0m);

        List<OrderHistoryEntry> history = [new(now, "Created", actor, $"Sipariş oluşturuldu ({orderNo}).")];

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var dupCheck = conn.Command("SELECT COUNT(*) FROM dbo.Orders WHERE TenantId = @t AND OrderNumber = @no");
        if ((int)(await dupCheck.With("@t", tenantId).With("@no", orderNo).ExecuteScalarAsync(ct) ?? 0) > 0)
            throw new ConflictException("ORDER_DUPLICATE", $"'{orderNo}' numaralı sipariş zaten mevcut.");

        await using var cmd = conn.Command("""
            INSERT dbo.Orders
                (Id, TenantId, OrderNumber, Channel, StoreName, Status, FulfillmentStatus, InvoiceStatus,
                 CustomerTaxId, CustomerTitle, CustomerEmail, CustomerPhone, ShippingAddressJson, BillingAddressJson,
                 Currency, Subtotal, TaxTotal, DiscountTotal, ShippingCost, CostTotal, CommissionTotal, RefundAmount, PayableAmount,
                 PaymentMethod, PaymentStatus, ItemsJson, HistoryJson, Notes, OrderedAt, CreatedBy, CreatedAt, UpdatedAt)
            VALUES
                (@id, @t, @no, @ch, @st, 'New', 'Unfulfilled', 'Pending',
                 @vkn, @cus, @mail, @tel, @ship, @bill,
                 @cur, @sub, @tax, @disc, @sc, @cost, @comm, 0, @pay,
                 @pm, @ps, @items, @hist, @notes, @at, @by, @at, @at);
            """);
        await cmd.With("@id", id).With("@t", tenantId).With("@no", orderNo)
            .With("@ch", string.IsNullOrWhiteSpace(req.Channel) ? "Manual" : req.Channel.Trim())
            .With("@st", string.IsNullOrWhiteSpace(req.StoreName) ? "Merkez" : req.StoreName.Trim())
            .With("@vkn", NullIfEmpty(req.CustomerTaxId)).With("@cus", req.CustomerTitle.Trim())
            .With("@mail", NullIfEmpty(req.CustomerEmail)).With("@tel", NullIfEmpty(req.CustomerPhone))
            .WithMax("@ship", req.ShippingAddress is null ? null : JsonDefaults.Serialize(req.ShippingAddress))
            .WithMax("@bill", req.BillingAddress is null ? null : JsonDefaults.Serialize(req.BillingAddress))
            .With("@cur", string.IsNullOrWhiteSpace(req.Currency) ? "TRY" : req.Currency.Trim().ToUpperInvariant())
            .With("@sub", totals.Subtotal).With("@tax", totals.TaxTotal).With("@disc", totals.DiscountTotal)
            .With("@sc", Math.Max(0m, req.ShippingCost)).With("@cost", totals.CostTotal)
            .With("@comm", Math.Max(0m, req.CommissionTotal)).With("@pay", totals.PayableAmount)
            .With("@pm", req.PaymentMethod?.Trim() ?? "Kredi Kartı").With("@ps", req.PaymentStatus?.Trim() ?? "Paid")
            .WithMax("@items", JsonDefaults.Serialize(req.Items))
            .WithMax("@hist", JsonDefaults.Serialize(history))
            .WithMax("@notes", req.Notes?.Trim())
            .With("@by", actor).With("@at", now).ExecuteNonQueryAsync(ct);

        return await GetAsync(tenantId, id, ct);
    }

    public async Task<int> SyncFromIntegrationsAndInvoicesAsync(Guid tenantId, string actor, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var added = 0;
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);

        await using var cmd = conn.Command("""
            SELECT i.Id AS InvoiceId, i.Status AS InvoiceStatus, JSON_VALUE(i.ContentJson, '$.orderNumber') AS OrderNumber, i.Currency, i.PayableAmount,
                   i.ContentJson, i.CreatedAt, io.IntegrationId, io.ExternalId, ig.Kind, ig.Name
            FROM dbo.Invoices i
            LEFT JOIN dbo.IntegrationOrders io ON io.InvoiceId = i.Id AND io.TenantId = i.TenantId
            LEFT JOIN dbo.Integrations ig ON ig.Id = io.IntegrationId AND ig.TenantId = i.TenantId
            WHERE i.TenantId = @t
              AND (JSON_VALUE(i.ContentJson, '$.orderNumber') IS NOT NULL OR io.ExternalId IS NOT NULL)
              AND NOT EXISTS (SELECT 1 FROM dbo.Orders o WHERE o.TenantId = @t AND (o.InvoiceId = i.Id OR (io.ExternalId IS NOT NULL AND o.ExternalId = io.ExternalId)))
            ORDER BY i.CreatedAt DESC
            """);
        cmd.With("@t", tenantId);

        var candidates = new List<(Guid InvId, string InvStatus, string OrderNo, string Cur, decimal Pay, string ContentJson, DateTimeOffset At, Guid? IntId, string? ExtId, string Channel, string Store)>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                var orderNo = r.GetNullableString("OrderNumber") ?? r.GetNullableString("ExternalId") ?? $"FAT-{r.Get<Guid>("InvoiceId").ToString("N")[..8]}";
                candidates.Add((
                    r.GetGuid(0),
                    r.GetString(1),
                    orderNo,
                    r.GetString(3),
                    r.GetDecimal(4),
                    r.GetString(5),
                    r.GetDateTimeOffset(6),
                    r.GetNullableGuid(7),
                    r.GetNullableString(8),
                    r.GetNullableString(9) ?? "Manual",
                    r.GetNullableString(10) ?? "Panel"));
            }
        }

        foreach (var c in candidates)
        {
            var content = JsonDefaults.Deserialize<InvoiceContent>(c.ContentJson);
            var items = content.Lines.Select(l => new OrderItem(l.ProductCode, l.Name, l.Quantity, l.UnitCode, l.UnitPrice, l.DiscountAmount, l.VatRate)).ToList();
            var shipAddr = new OrderAddress(content.Customer.Title, content.Customer.City, content.Customer.District,
                string.Join(" ", new[] { content.Customer.Neighborhood, content.Customer.Street, content.Customer.BuildingNumber }.Where(x => !string.IsNullOrWhiteSpace(x))),
                content.Customer.PostalCode, content.Customer.Country);
            List<OrderHistoryEntry> history = [new(now, "Synced", actor, $"Fatura ({c.InvId}) / Entegrasyon ({c.Channel}) üzerinden aktarıldı.")];

            await using var existsNo = conn.Command("SELECT COUNT(*) FROM dbo.Orders WHERE TenantId = @t AND OrderNumber = @no");
            if ((int)(await existsNo.With("@t", tenantId).With("@no", c.OrderNo).ExecuteScalarAsync(ct) ?? 0) > 0)
                continue;

            await using var ins = conn.Command("""
                INSERT dbo.Orders
                    (Id, TenantId, OrderNumber, ExternalId, Channel, StoreName, IntegrationId, Status, FulfillmentStatus, InvoiceStatus, InvoiceId,
                     CustomerTaxId, CustomerTitle, CustomerEmail, CustomerPhone, ShippingAddressJson, BillingAddressJson,
                     Currency, Subtotal, TaxTotal, DiscountTotal, ShippingCost, CostTotal, CommissionTotal, RefundAmount, PayableAmount, PaymentMethod, PaymentStatus,
                     ItemsJson, HistoryJson, Notes, OrderedAt, CreatedBy, CreatedAt, UpdatedAt)
                VALUES
                    (@id, @t, @no, @ext, @ch, @st, @iid, @ost, 'Unfulfilled', 'Invoiced', @inv,
                     @vkn, @cus, @mail, @tel, @ship, @ship,
                     @cur, @sub, @tax, @disc, 0, 0, 0, 0, @pay, 'Entegrasyon', 'Paid',
                     @items, @hist, @notes, @ord, @by, @at, @at);
                """);
            await ins.With("@id", Guid.CreateVersion7(now)).With("@t", tenantId).With("@no", c.OrderNo).With("@ext", c.ExtId)
                .With("@ch", c.Channel).With("@st", c.Store).With("@iid", c.IntId)
                .With("@ost", c.InvStatus is "Cancelled" or "Rejected" ? "Cancelled" : "Completed").With("@inv", c.InvId)
                .With("@vkn", content.Customer.TaxId).With("@cus", content.Customer.Title)
                .With("@mail", content.Customer.Email).With("@tel", content.Customer.Phone)
                .WithMax("@ship", JsonDefaults.Serialize(shipAddr))
                .With("@cur", c.Cur).With("@sub", content.Totals.LineExtensionAmount + content.Totals.AllowanceTotalAmount).With("@tax", content.Totals.VatTotal)
                .With("@disc", content.Totals.AllowanceTotalAmount).With("@pay", c.Pay)
                .WithMax("@items", JsonDefaults.Serialize(items))
                .WithMax("@hist", JsonDefaults.Serialize(history))
                .WithMax("@notes", content.Notes.FirstOrDefault())
                .With("@ord", c.At).With("@by", actor).With("@at", now).ExecuteNonQueryAsync(ct);
            added++;
        }

        return added;
    }

    public async Task<OrderView> UpdateStatusAsync(Guid tenantId, Guid id, string? status, string? fulfillmentStatus, string actor, CancellationToken ct)
    {
        var current = await GetAsync(tenantId, id, ct);
        var now = clock.UtcNow;
        var nextStatus = string.IsNullOrWhiteSpace(status) ? current.Status : status.Trim();
        var nextFulfill = string.IsNullOrWhiteSpace(fulfillmentStatus) ? current.FulfillmentStatus : fulfillmentStatus.Trim();
        if (current.Status is "Cancelled" or "Returned" && current.Status != nextStatus)
            throw new ConflictException("ORDER_REFUNDED", "İptal veya iade edilmiş sipariş yeniden açılamaz.");
        var refund = nextStatus is "Cancelled" or "Returned" ? current.PayableAmount : current.RefundAmount;
        var history = current.History.Append(new OrderHistoryEntry(now, "StatusChanged", actor,
            $"Durum: {nextStatus} · Sevkiyat: {nextFulfill}")).ToList();

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("UPDATE dbo.Orders SET Status = @s, FulfillmentStatus = @f, RefundAmount = @ref, HistoryJson = @h, UpdatedAt = @at WHERE Id = @id AND TenantId = @t");
        await cmd.With("@s", nextStatus).With("@f", nextFulfill).With("@ref", refund)
            .WithMax("@h", JsonDefaults.Serialize(history)).With("@at", now).With("@id", id).With("@t", tenantId).ExecuteNonQueryAsync(ct);
        return await GetAsync(tenantId, id, ct);
    }

    internal static string InvoiceLock(string orderNumber) => "order-invoice:" + Hashing.Sha256Hex(orderNumber);

    public async Task<(OrderView Order, Guid InvoiceId)> CreateInvoiceAsync(Guid tenantId, Guid orderId, bool autoApprove, string actor, CancellationToken ct)
    {
        var order = await GetAsync(tenantId, orderId, ct);
        if (order.Status is "Cancelled" or "Returned")
            throw new ConflictException("ORDER_CANCELLED_INVOICE", "İptal veya iade edilmiş sipariş için fatura oluşturulamaz.");
        if (order.InvoiceId is { } existingId)
            return (order, existingId);

        CargoShipmentView? shipment = null;
        if (order.CargoShipmentId is { } shipId)
        {
            try { shipment = await cargoService.GetShipmentAsync(tenantId, shipId, ct); } catch (NotFoundException) { }
        }
        var carrierInfo = shipment is null
            ? null
            : await cargoService.FindCarrierAsync(tenantId, shipment.CarrierCode, ct);

        var addr = order.BillingAddress ?? order.ShippingAddress;
        var taxId = !string.IsNullOrWhiteSpace(order.CustomerTaxId) ? order.CustomerTaxId.Trim() : TaxIdentifier.AnonymousConsumer;
        var draft = new Invoice
        {
            Profile = taxId.Length == 10 ? InvoiceProfile.TICARIFATURA : InvoiceProfile.EARSIVFATURA,
            TypeCode = InvoiceTypeCode.SATIS,
            Currency = order.Currency,
            OrderNumber = order.OrderNumber,
            OrderDate = DateOnly.FromDateTime(TurkeyTime.ToTurkey(order.OrderedAt).DateTime),
            OrderId = order.Id,
            CargoShipmentId = shipment?.Id ?? order.CargoShipmentId,
            DeliveryMode = shipment is not null ? "Cargo" : "Physical",
            CargoCarrierCode = shipment?.CarrierCode,
            CargoCarrierName = shipment?.CarrierName ?? carrierInfo?.LegalTitle,
            CargoCarrierTaxId = carrierInfo?.TaxId,
            CargoTrackingNumber = shipment?.TrackingNumber,
            Customer = new InvoiceParty
            {
                TaxId = taxId,
                Kind = taxId.Length == 11 ? PartyKind.NaturalPerson : PartyKind.LegalEntity,
                Regime = taxId == TaxIdentifier.AnonymousConsumer ? BookkeepingRegime.NotATaxpayer : BookkeepingRegime.Bilanco,
                Title = order.CustomerTitle,
                City = string.IsNullOrWhiteSpace(addr?.City) ? "Ankara" : addr!.City!,
                District = addr?.District,
                Street = addr?.Address,
                PostalCode = addr?.PostalCode,
                Country = addr?.Country ?? "Türkiye",
                Email = order.CustomerEmail,
                Phone = order.CustomerPhone,
            },
            Lines =
            [
                .. order.Items.Select(it => new InvoiceLine
                {
                    ProductCode = it.ProductCode,
                    Name = it.Name,
                    Quantity = it.Quantity,
                    UnitCode = string.IsNullOrWhiteSpace(it.UnitCode) ? "C62" : it.UnitCode,
                    UnitPrice = it.UnitPrice,
                    DiscountAmount = it.DiscountAmount,
                    VatRate = it.VatRate,
                }),
                .. (order.ShippingCost > 0
                    ? [new InvoiceLine
                    {
                        ProductCode = "KARGO",
                        Name = "Kargo / Teslimat Hizmeti",
                        Quantity = 1,
                        UnitCode = "C62",
                        UnitPrice = order.ShippingCost,
                        DiscountAmount = 0,
                        VatRate = 20,
                        VatIncluded = true,
                    }]
                    : Array.Empty<InvoiceLine>()),
            ],
            Notes = string.IsNullOrWhiteSpace(order.Notes) ? [] : [order.Notes],
        };

        var key = $"order:{order.Id:N}";
        await using var orderLock = await connections.AcquireTenantLockAsync(tenantId, InvoiceLock(order.OrderNumber), ct, 15_000);
        if (await integrationOrders.SimilarInvoiceAsync(tenantId, key, order.OrderNumber, taxId, order.PayableAmount, order.Currency, clock.UtcNow.AddDays(-90), ct) is { } similar)
            throw new ConflictException("ORDER_POSSIBLY_INVOICED", $"Aynı sipariş numarası, alıcı ve tutarla {similar} faturası var. Mükerrer kesilmemesi için sipariş faturaya çevrilmedi.");
        var (inv, _) = await invoiceService.CreateDraftAsync(draft, key, ct);
        if (autoApprove)
        {
            await invoiceService.SubmitAsync(inv.Id, ct);
        }

        var now = clock.UtcNow;
        var history = order.History.Append(new OrderHistoryEntry(now, "Invoiced", actor, $"Resmi fatura taslağı oluşturuldu ({inv.DraftNumber}).")).ToList();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("UPDATE dbo.Orders SET InvoiceId = @iid, InvoiceStatus = 'Invoiced', HistoryJson = @h, UpdatedAt = @at WHERE Id = @id AND TenantId = @t");
        await cmd.With("@iid", inv.Id).WithMax("@h", JsonDefaults.Serialize(history)).With("@at", now).With("@id", orderId).With("@t", tenantId).ExecuteNonQueryAsync(ct);

        return (await GetAsync(tenantId, orderId, ct), inv.Id);
    }

    public async Task AttachInvoiceAsync(Guid tenantId, Guid orderId, Guid invoiceId, string draftNumber, string actor, CancellationToken ct)
    {
        var order = await GetAsync(tenantId, orderId, ct);
        if (order.Status is "Cancelled" or "Returned")
            throw new ConflictException("ORDER_CANCELLED_INVOICE", "İptal veya iade edilmiş siparişe fatura bağlanamaz.");
        if (order.InvoiceId is { } existing && existing != invoiceId)
            throw new ConflictException("ORDER_ALREADY_INVOICED", $"Bu siparişe zaten başka bir fatura atanmış ({existing}).");

        var now = clock.UtcNow;
        var history = order.History.Append(new OrderHistoryEntry(now, "Invoiced", actor, $"Fatura oluşturma ekranından bağlandı ({draftNumber}).")).ToList();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("UPDATE dbo.Orders SET InvoiceId = @iid, InvoiceStatus = 'Invoiced', HistoryJson = @h, UpdatedAt = @at WHERE Id = @id AND TenantId = @t");
        await cmd.With("@iid", invoiceId).WithMax("@h", JsonDefaults.Serialize(history)).With("@at", now).With("@id", orderId).With("@t", tenantId).ExecuteNonQueryAsync(ct);
    }

    public async Task<CargoShipmentView> CreateCargoAsync(Guid tenantId, Guid orderId, string carrierCode, bool useKargonomi, bool selectCheapest, string actor, CancellationToken ct)
    {
        var order = await GetAsync(tenantId, orderId, ct);
        if (order.CargoShipmentId is { } existingCargo)
            throw new ConflictException("ORDER_CARGO_EXISTS", $"Bu sipariş için zaten aktif kargo gönderisi oluşturulmuş ({existingCargo}).");

        var addr = order.ShippingAddress ?? order.BillingAddress;
        var shipment = await cargoService.CreateShipmentAsync(tenantId, new CreateCargoShipmentRequest(
            order.Id,
            order.InvoiceId,
            carrierCode,
            useKargonomi,
            selectCheapest,
            order.CustomerTitle,
            order.CustomerPhone,
            addr?.City ?? "İstanbul",
            addr?.District ?? "Merkez",
            addr?.Address ?? "Belirtilmedi",
            1m,
            1m,
            1), actor, ct);

        await UpdateStatusAsync(tenantId, orderId, order.Status is "New" or "PendingApproval" ? "Preparing" : order.Status, "ReadyToShip", actor, ct);
        return shipment;
    }

    public async Task<object> GetSyncLogsAsync(Guid tenantId, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var cmd = conn.Command("""
            SELECT TOP (100) d.Id, i.Name AS IntegrationName, d.EventType, d.Status, d.HttpStatus, d.Error, d.ExternalId, d.CreatedAt
            FROM dbo.IntegrationDeliveries d
            LEFT JOIN dbo.Integrations i ON i.Id = d.IntegrationId AND i.TenantId = d.TenantId
            WHERE d.TenantId = @t AND d.Direction = 'In'
            ORDER BY d.CreatedAt DESC
            """);
        cmd.With("@t", tenantId);
        var list = new List<object>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new
            {
                id = r.Get<Guid>(0),
                integrationName = r.GetNullableString(1) ?? "Sistem",
                eventType = r.Get<string>(2),
                status = r.Get<string>(3),
                httpStatus = r.IsDBNull(4) ? (int?)null : r.GetInt32(4),
                error = r.GetNullableString(5),
                externalId = r.GetNullableString(6),
                createdAt = r.GetDateTimeOffset(7),
            });
        }
        return list;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static OrderView Read(SqlDataReader r)
    {
        var items = JsonDefaults.Deserialize<List<OrderItem>>(r.Get<string>("ItemsJson"));
        var histJson = r.GetNullableString("HistoryJson");
        var history = string.IsNullOrWhiteSpace(histJson) ? [] : JsonDefaults.Deserialize<List<OrderHistoryEntry>>(histJson);
        var sub = r.Get<decimal>("Subtotal");
        var disc = r.Get<decimal>("DiscountTotal");
        var cost = HasCol(r, "CostTotal") ? r.Get<decimal>("CostTotal") : 0m;
        var comm = HasCol(r, "CommissionTotal") ? r.Get<decimal>("CommissionTotal") : 0m;
        var refAmt = HasCol(r, "RefundAmount") ? r.Get<decimal>("RefundAmount") : 0m;
        var profit = decimal.Round((sub - disc) - cost - comm - NetRefund(refAmt, r.Get<decimal>("PayableAmount"), sub - disc), 2, MidpointRounding.AwayFromZero);

        return new OrderView(
            r.Get<Guid>("Id"),
            r.Get<string>("OrderNumber"),
            r.GetNullableString("ExternalId"),
            r.Get<string>("Channel"),
            r.GetNullableString("StoreName"),
            r.GetNullableGuid("IntegrationId"),
            r.Get<string>("Status"),
            r.Get<string>("FulfillmentStatus"),
            r.Get<string>("InvoiceStatus"),
            r.GetNullableGuid("InvoiceId"),
            r.GetNullableGuid("CargoShipmentId"),
            r.GetNullableGuid("CustomerId"),
            r.GetNullableString("CustomerTaxId"),
            r.Get<string>("CustomerTitle"),
            r.GetNullableString("CustomerEmail"),
            r.GetNullableString("CustomerPhone"),
            string.IsNullOrWhiteSpace(r.GetNullableString("ShippingAddressJson")) ? null : JsonDefaults.Deserialize<OrderAddress>(r.Get<string>("ShippingAddressJson")),
            string.IsNullOrWhiteSpace(r.GetNullableString("BillingAddressJson")) ? null : JsonDefaults.Deserialize<OrderAddress>(r.Get<string>("BillingAddressJson")),
            r.Get<string>("Currency"),
            sub,
            r.Get<decimal>("TaxTotal"),
            disc,
            r.Get<decimal>("ShippingCost"),
            cost,
            comm,
            refAmt,
            r.Get<decimal>("PayableAmount"),
            profit,
            r.GetNullableString("PaymentMethod"),
            r.GetNullableString("PaymentStatus"),
            items,
            history,
            r.GetNullableString("Notes"),
            r.Get<DateTimeOffset>("OrderedAt"),
            r.Get<string>("CreatedBy"),
            r.Get<DateTimeOffset>("CreatedAt"),
            r.Get<DateTimeOffset>("UpdatedAt"));
    }

    private static bool HasCol(SqlDataReader r, string col)
    {
        for (var i = 0; i < r.FieldCount; i++)
            if (string.Equals(r.GetName(i), col, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
