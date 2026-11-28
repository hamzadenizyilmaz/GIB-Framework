namespace GIBFramework.Services.Cargo;

public sealed record CargoCarrierSeed(
    string Code,
    string BrandName,
    string LegalTitle,
    string? TaxOffice,
    string? TaxId,
    string? Website,
    string? ApiBaseUrl,
    bool IsAggregator = false,
    bool IsDefault = false);

public sealed record ShippingProviderCapability(
    string Code,
    string BrandName,
    bool IsAggregator,
    string AuthType,
    IReadOnlyList<string> RequiredFields,
    bool SupportsLiveRates,
    bool SupportsDrafts,
    bool SupportsShipmentCreation,
    bool SupportsOfficialPdfLabel,
    bool SupportsTracking,
    bool SupportsCancellation,
    bool SupportsWebhooks,
    string OfficialDocsUrl,
    string IntegrationStatus);

public sealed record CargoCarrierSettings(
    bool PricesIncludeVat = true,
    decimal VatRate = 20m);

public sealed record CargoCarrierView(
    Guid Id,
    string Code,
    string BrandName,
    string LegalTitle,
    string? TaxOffice,
    string? TaxId,
    string? Website,
    bool IsAggregator,
    bool IsEnabled,
    bool IsDefault,
    string? ApiBaseUrl,
    string? AccountCode,
    bool HasCredentials,
    Guid? SyncedCustomerId,
    DateTimeOffset UpdatedAt,
    CargoCarrierSettings? Settings = null);

public sealed record UpdateCargoCarrierRequest(
    string LegalTitle,
    string? TaxOffice,
    string? TaxId,
    bool IsEnabled,
    bool IsDefault,
    string? ApiBaseUrl,
    string? AccountCode,
    string? ApiKey,
    string? ApiSecret,
    CargoCarrierSettings? Settings = null);

public sealed record CargoQuote(
    string CarrierCode,
    string CarrierName,
    string ServiceName,
    decimal? PriceInclVat,
    string Currency,
    int? EstimatedDays,
    string ProviderId,
    bool Cheapest = false,
    decimal? PriceExclVat = null,
    decimal VatRate = 20m,
    bool Available = true,
    string? UnavailableReason = null,
    DateTimeOffset? QuotedAt = null,
    string Source = "KargonomiLive");

public sealed record CargoQuoteComparisonResult(
    bool Succeeded,
    bool RequiresConfiguration,
    string? ExternalShipmentId,
    IReadOnlyList<CargoQuote> Quotes,
    DateTimeOffset QuotedAt,
    string? Message,
    int? HttpStatus = null,
    string? CorrelationId = null);

public sealed record CargoMovement(
    DateTimeOffset At,
    string Status,
    string Location,
    string Description);

public sealed record CargoSenderInfo(
    string Name,
    string? Phone,
    string City,
    string? District,
    string Address,
    string? Email = null,
    string? TaxId = null,
    string? TaxOffice = null);

public sealed record CargoShipmentView(
    Guid Id,
    Guid? OrderId,
    Guid? InvoiceId,
    string CarrierCode,
    string CarrierName,
    string Aggregator,
    string? ExternalShipmentId,
    string? TrackingNumber,
    string? Barcode,
    string LabelFormat,
    string? LabelUrl,
    bool HasLabel,
    string Status,
    string ReceiverName,
    string? ReceiverPhone,
    string ReceiverCity,
    string? ReceiverDistrict,
    string ReceiverAddress,
    decimal WeightKg,
    decimal Desi,
    int PackageCount,
    decimal QuotedPrice,
    string Currency,
    IReadOnlyList<CargoQuote> Quotes,
    IReadOnlyList<CargoMovement> History,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? SenderName = null,
    string? SenderPhone = null,
    string? SenderCity = null,
    string? SenderDistrict = null,
    string? SenderAddress = null,
    decimal? ConfirmedPrice = null,
    decimal? ActualCost = null,
    string? CancellationReason = null,
    string? ProviderError = null,
    string? LabelMimeType = null,
    DateTimeOffset? LabelFetchedAt = null,
    string? RemoteStatus = null,
    string? TrackingUrl = null,
    string? ReceiverEmail = null,
    DateTimeOffset? NotificationSentAt = null);

public sealed record CargoNotificationResult(
    bool SmsSent,
    bool EmailSent,
    string Message);

public sealed record NotifyCargoShipmentRequest(
    string? Email = null,
    string? Phone = null);

public sealed record CargoPackageItem(
    string? ReferenceNo,
    decimal Desi,
    decimal WeightKg,
    string Content);

public sealed record CarrierResourceOption(
    string Id,
    string Name,
    string? Detail = null);

public sealed record CarrierResourcesResult(
    bool Succeeded,
    string ResourceType,
    IReadOnlyList<CarrierResourceOption> Items,
    string? Message = null,
    string? CreditSummary = null);

public sealed record FetchCarrierResourcesRequest(
    string? ApiBaseUrl = null,
    string? AccountCode = null,
    string? ApiKey = null,
    string? ApiSecret = null);

public sealed record CreateCargoShipmentRequest(
    Guid? OrderId,
    Guid? InvoiceId,
    string CarrierCode,
    bool UseKargonomi,
    bool SelectCheapest,
    string ReceiverName,
    string? ReceiverPhone,
    string ReceiverCity,
    string? ReceiverDistrict,
    string ReceiverAddress,
    decimal WeightKg,
    decimal Desi,
    int PackageCount,
    string? SenderName = null,
    string? SenderPhone = null,
    string? SenderCity = null,
    string? SenderDistrict = null,
    string? SenderAddress = null,
    string? ReceiverEmail = null,
    string? ContentDescription = null,
    string? ExistingExternalShipmentId = null,
    string? SelectedProviderId = null,
    bool SaveAsDraft = false,
    string? ReceiverTaxId = null,
    string? ReceiverTaxOffice = null,
    string? ReceiverPhone2 = null,
    IReadOnlyList<CargoPackageItem>? Packages = null);

public sealed record ConfirmCargoShipmentRequest(
    string? CarrierCode = null,
    string? ProviderId = null,
    bool SelectCheapest = false);

public sealed record CargoQuoteRequest(
    decimal Desi = 1,
    decimal WeightKg = 1,
    string City = "İstanbul",
    string? District = null,
    string? ReceiverName = null,
    string? ReceiverPhone = null,
    string? ReceiverAddress = null,
    int PackageCount = 1,
    string? SenderName = null,
    string? SenderPhone = null,
    string? SenderCity = null,
    string? SenderDistrict = null,
    string? SenderAddress = null,
    string? ExistingExternalShipmentId = null,
    string? ContentDescription = null,
    string? ReceiverEmail = null,
    string? ReceiverTaxId = null,
    string? ReceiverTaxOffice = null,
    string? ReceiverPhone2 = null,
    IReadOnlyList<CargoPackageItem>? Packages = null);

public sealed record CargoReturnCodeView(
    Guid Id,
    Guid? OrderId,
    Guid? ShipmentId,
    string CarrierCode,
    string CarrierName,
    string ReturnCode,
    string? Reason,
    string CustomerName,
    string? CustomerPhone,
    DateTimeOffset ExpiresAt,
    string Status,
    string CreatedBy,
    DateTimeOffset CreatedAt);

public sealed record CreateCargoReturnCodeRequest(
    Guid? OrderId,
    Guid? ShipmentId,
    string CarrierCode,
    string CustomerName,
    string? CustomerPhone,
    string? Reason,
    int ValidDays = 14);

public sealed record KargonomiLocationItem(int Id, string Name);

public sealed record ProviderShipmentResult(
    bool Succeeded,
    int? HttpStatus,
    string? ExternalId,
    string? TrackingNumber,
    string? Barcode,
    string? CarrierCode,
    string? CarrierName,
    decimal? ConfirmedPrice,
    string? LabelUrl,
    byte[]? LabelPdfBytes,
    string? RemoteStatus,
    string Note,
    string? ErrorMessage = null);

public sealed record ProviderLabelResult(
    bool Succeeded,
    int? HttpStatus,
    byte[]? PdfBytes,
    string? MimeType,
    string? ErrorMessage);

public sealed record ProviderCancelResult(
    bool Succeeded,
    int? HttpStatus,
    string Note,
    string? ErrorMessage = null);

public sealed record ProviderTrackingResult(
    bool Succeeded,
    int? HttpStatus,
    string? Status,
    string? RemoteStatus,
    string? TrackingNumber,
    string? Barcode,
    string? CarrierName,
    decimal? ConfirmedPrice,
    decimal? RealPrice,
    string? Note,
    string? ErrorMessage = null);
