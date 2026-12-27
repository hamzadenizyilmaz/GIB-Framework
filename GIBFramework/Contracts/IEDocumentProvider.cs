namespace GIBFramework.Contracts;

public sealed record TaxpayerLookupResult(
    string TaxId,
    bool IsEFaturaRegistered,
    string? Title,
    IReadOnlyList<string> Aliases,
    DateOnly? RegisteredSince,
    string Source);

public enum SendOutcome
{
    Accepted,

    Rejected,

    Unknown,
}

public sealed record SendRequest(
    Guid TenantId,
    Guid InvoiceId,
    Guid Ettn,
    string DocumentNumber,
    EDocumentType DocumentType,
    string IdempotencyKey,
    byte[] SignedUbl,
    string? CustomerAlias,
    GibConnection? Connection = null);

/// <summary>Belgenin gönderildiği resmî GİB bağlantısı; belgeyle birlikte saklanır ve durum sorgusu da aynı bağlantıyı kullanır.</summary>
public sealed record GibConnection(Guid ProfileId, GibPortalEnvironment Environment, string? Endpoint, string SenderAlias,
    EDocumentType DocumentType = EDocumentType.EFatura);

public sealed record SendResult(SendOutcome Outcome, string? ProviderReference, string? Message, byte[] RawRequest, byte[] RawResponse);

public enum ProviderDocumentState
{
    NotFound,
    Received,
    Sent,
    Delivered,
    Accepted,
    Rejected,
    Cancelled,

    /// <summary>Sağlayıcı yanıt verdi ancak belgenin sonucu bundan çıkarılamıyor; hiçbir durum geçişi yapılmaz.</summary>
    Unknown,
}

public sealed record ProviderStatusResult(ProviderDocumentState State, string? ProviderReference, string? Message, DateTimeOffset CheckedAt);

public sealed record ProviderCancellationResult(bool Success, string? ProviderReference, string? Message);

public sealed record ProviderCapabilities(
    string Provider,
    string Channel,
    string Protocol,
    string ContractVersion,
    bool CanLookupTaxpayer,
    bool CanSendEFatura,
    bool CanSendEArsiv,
    bool CanListOutgoing,
    bool CanListIncoming,
    bool CanDownloadPdf,
    bool CanDownloadXml,
    bool CanSendCommercialResponse,
    bool CanCancelEArsiv,
    bool CanQueryEArchiveReport,
    bool SupportsConnectionTest,
    bool RequiresLocalSmartCard,
    string[] SupportedEnvironments,
    string Notes);

public interface IEDocumentProvider
{
    string Name { get; }

    ProviderCapabilities Capabilities => new(
        Provider: Name,
        Channel: "Integrator",
        Protocol: "Internal",
        ContractVersion: "1.0",
        CanLookupTaxpayer: true,
        CanSendEFatura: true,
        CanSendEArsiv: true,
        CanListOutgoing: false,
        CanListIncoming: false,
        CanDownloadPdf: false,
        CanDownloadXml: false,
        CanSendCommercialResponse: false,
        CanCancelEArsiv: true,
        CanQueryEArchiveReport: false,
        SupportsConnectionTest: true,
        RequiresLocalSmartCard: false,
        SupportedEnvironments: ["Test"],
        Notes: "Standart sağlayıcı arayüzü.");

    Task<TaxpayerLookupResult> LookupTaxpayerAsync(string taxId, CancellationToken cancellationToken);

    Task<SendResult> SendAsync(SendRequest request, CancellationToken cancellationToken);

    Task<ProviderStatusResult> GetStatusAsync(Guid tenantId, Guid ettn, GibConnection? connection, CancellationToken cancellationToken);

    Task<ProviderCancellationResult> CancelArchiveInvoiceAsync(Guid tenantId, Guid ettn, string reason, CancellationToken cancellationToken);
}
