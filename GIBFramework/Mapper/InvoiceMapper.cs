using GIBFramework.DTOs;
using GIBFramework.Models.Tenancy;

namespace GIBFramework.Mapper;

public static class InvoiceMapper
{
    public static Invoice ToDraft(this CreateInvoiceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new Invoice
        {
            DeliveryDate = request.DeliveryDate,
            Profile = request.Profile,
            TypeCode = request.TypeCode,
            Currency = request.Currency.Trim().ToUpperInvariant(),
            ExchangeRate = request.ExchangeRate,
            Customer = request.Customer.ToParty(),
            Lines = [.. request.Lines.Select(l => new InvoiceLine
            {
                ProductCode = Clean(l.ProductCode),
                Name = l.Name.Trim(),
                Description = Clean(l.Description),
                Quantity = l.Quantity,
                UnitCode = string.IsNullOrWhiteSpace(l.UnitCode) ? "C62" : l.UnitCode.Trim().ToUpperInvariant(),
                UnitPrice = l.UnitPrice,
                DiscountAmount = l.DiscountAmount,
                VatRate = l.VatRate,
                VatIncluded = l.VatIncluded,
                VatExemptionCode = Clean(l.VatExemptionCode),
                WithholdingCode = Clean(l.WithholdingCode),
            })],
            Notes = [.. (request.Notes ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())],
            DespatchRequired = request.DespatchRequired ?? false,
            DespatchNumber = Clean(request.DespatchNumber),
            DespatchDate = request.DespatchDate,
            OrderNumber = Clean(request.OrderNumber),
            OrderId = request.OrderId,
            CargoShipmentId = request.CargoShipmentId,
            DeliveryMode = Clean(request.DeliveryMode),
            CargoCarrierCode = Clean(request.CargoCarrierCode),
            CargoCarrierName = Clean(request.CargoCarrierName),
            CargoCarrierTaxId = Clean(request.CargoCarrierTaxId),
            CargoTrackingNumber = Clean(request.CargoTrackingNumber),
            SendingType = request.SendingType,
            InternetSale = request.InternetSale?.ToModel(),
        };
    }

    private static InternetSale ToModel(this InternetSaleDto dto) => new()
    {
        WebAddress = Clean(dto.WebAddress),
        PaymentMethod = Clean(dto.PaymentMethod),
        PaymentDescription = Clean(dto.PaymentDescription),
        PaymentAgent = Clean(dto.PaymentAgent),
        PaymentDate = dto.PaymentDate,
        ShipmentDate = dto.ShipmentDate,
        CarrierTaxId = Clean(dto.CarrierTaxId),
        CarrierTitle = Clean(dto.CarrierTitle),
    };

    public static InvoiceParty ToParty(this PartyDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var taxId = string.IsNullOrWhiteSpace(dto.TaxId) ? TaxIdentifier.AnonymousConsumer : dto.TaxId.Trim();
        return new InvoiceParty
        {
            TaxId = taxId,
            Kind = taxId.Length == 11 ? PartyKind.NaturalPerson : dto.Kind,
            Regime = taxId == TaxIdentifier.AnonymousConsumer ? BookkeepingRegime.NotATaxpayer : dto.Regime,
            Title = dto.Title.Trim(),
            FirstName = Clean(dto.FirstName),
            FamilyName = Clean(dto.FamilyName),
            TaxOffice = Clean(dto.TaxOffice),
            Neighborhood = Clean(dto.Neighborhood),
            Street = Clean(dto.Street),
            BuildingNumber = Clean(dto.BuildingNumber),
            District = Clean(dto.District),
            City = dto.City.Trim(),
            PostalCode = Clean(dto.PostalCode),
            Country = string.IsNullOrWhiteSpace(dto.Country) ? "Türkiye" : dto.Country.Trim(),
            Email = Clean(dto.Email),
            Phone = Clean(dto.Phone),
            Alias = Clean(dto.Alias),
        };
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static Tenant ToTenant(this CreateTenantRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        var profile = request.Profile.ToParty();
        profile.IsEFaturaRegistered = request.IsEFaturaRegistered;
        profile.IsEArchiveRegistered = request.IsEArchiveRegistered;
        return new Tenant
        {
            Id = Guid.CreateVersion7(now),
            Name = request.Name,
            Profile = profile,
            EFaturaPrefix = request.EFaturaPrefix,
            EArsivPrefix = request.EArsivPrefix,
            EArsivInternetPrefix = request.EArsivInternetPrefix,
            IsActive = true,
            CreatedAt = now,
        };
    }

    public static InvoiceView ToView(this Invoice invoice, bool maskPersonalData, string? accessCode = null, bool? shareable = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var d = invoice.Decision;
        return new InvoiceView
        {
            Id = invoice.Id,
            Ettn = invoice.Uuid,
            EttnStatus = Ettn.StatusOf(invoice),
            DocumentNumber = invoice.DocumentNumber,
            DraftNumber = invoice.DraftNumber,
            Status = invoice.Status,
            AllowedTransitions = DocumentLifecycle.AllowedFrom(invoice.Status),
            DocumentType = invoice.DocumentType,
            Profile = invoice.Profile,
            TypeCode = invoice.TypeCode,
            IssueDate = invoice.IssueDate,
            IssueTime = invoice.IssueTime,
            DeliveryDate = invoice.DeliveryDate,
            Currency = invoice.Currency,
            ExchangeRate = invoice.ExchangeRate,
            Supplier = invoice.Supplier,
            Customer = maskPersonalData ? Mask(invoice.Customer) : invoice.Customer,
            Lines = invoice.Lines,
            Notes = invoice.Notes,
            Tags = invoice.Tags,
            Totals = invoice.Totals,
            Decision = d is null ? null : new DecisionView(d.DecisionId, d.DocumentType, d.Validation, d.RoutingRuleVersion, d.LegalBasis, d.Explanation, d.Findings, d.UsesUnapprovedRules, d.RuleSetHash),
            LastError = invoice.LastError,
            ProviderReference = invoice.ProviderReference,
            CreatedBy = invoice.CreatedBy,
            CreatedAt = invoice.CreatedAt,
            ApprovedBy = invoice.ApprovedBy,
            SignedBy = invoice.SignedBy,
            SignedAt = invoice.SignedAt,
            SignedXmlSha256 = invoice.SignedXmlSha256,
            Shareable = shareable ?? Services.Messaging.InvoiceDocumentService.IsShareable(invoice),
            PortalReconciliationRequired = invoice.PortalSignatureRequested || invoice.PortalApprovalPending,
            IssuanceChannel = invoice.IssuanceChannel,
            PortalEnvironment = invoice.PortalEnvironment,
            DespatchNumber = invoice.DespatchNumber,
            DespatchRequired = invoice.DespatchRequired,
            DespatchDate = invoice.DespatchDate,
            OrderNumber = invoice.OrderNumber,
            OrderId = invoice.OrderId,
            CargoShipmentId = invoice.CargoShipmentId,
            DeliveryMode = invoice.DeliveryMode,
            InternetSale = invoice.InternetSale,
            CargoCarrierCode = invoice.CargoCarrierCode,
            CargoCarrierName = invoice.CargoCarrierName,
            CargoCarrierTaxId = invoice.CargoCarrierTaxId,
            CargoTrackingNumber = invoice.CargoTrackingNumber,
            AccessCode = maskPersonalData ? null : accessCode ?? invoice.AccessCode,
            UpdatedAt = invoice.UpdatedAt,
        };
    }

    private static InvoiceParty Mask(InvoiceParty party)
    {
        if (party.TaxId.Length != 11 || !TaxIdentifier.TryParse(party.TaxId, out var id, out _))
        {
            return party;
        }

        return new InvoiceParty
        {
            TaxId = id.Masked(),
            Kind = party.Kind,
            Regime = party.Regime,
            Title = party.Title,
            FirstName = party.FirstName,
            FamilyName = party.FamilyName,
            TaxOffice = party.TaxOffice,
            Neighborhood = party.Neighborhood,
            Street = party.Street,
            BuildingNumber = party.BuildingNumber,
            District = party.District,
            City = party.City,
            PostalCode = party.PostalCode,
            Country = party.Country,
            Email = party.Email is null ? null : "***",
            Phone = party.Phone is null ? null : "***",
            Alias = party.Alias,
            IsEFaturaRegistered = party.IsEFaturaRegistered,
            IsEArchiveRegistered = party.IsEArchiveRegistered,
            Website = party.Website,
            Fax = party.Fax,
            TradeRegistryNumber = party.TradeRegistryNumber,
            MersisNumber = party.MersisNumber,
        };
    }
}
