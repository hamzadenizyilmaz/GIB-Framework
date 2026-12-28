namespace GIBFramework.Models.Invoices;

public enum EttnStatus
{
    LocalDraft,
    PortalDraft,
    Pending,
    Test,
    Verified,
    Rejected,
}

public static class Ettn
{
    public static EttnStatus StatusOf(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return StatusOf(invoice.IssuanceChannel, invoice.Status, invoice.ProviderReference,
            invoice.IssuanceChannel == IssuanceChannel.Integrator ? invoice.GibConnection?.Environment : invoice.PortalEnvironment,
            invoice.PortalEvidenceVerified, invoice.PortalSignatureRequested || invoice.PortalApprovalPending);
    }

    public static EttnStatus StatusOf(IssuanceChannel channel, DocumentStatus status, string? providerReference, GibPortalEnvironment? environment,
        bool evidenceVerified, bool signaturePending)
    {
        switch (status)
        {
            case DocumentStatus.Rejected or DocumentStatus.Failed:
                return EttnStatus.Rejected;
            case DocumentStatus.Signing:
                return channel == IssuanceChannel.Integrator ? EttnStatus.LocalDraft : signaturePending ? EttnStatus.Pending : EttnStatus.PortalDraft;
            case DocumentStatus.Signed or DocumentStatus.Queued:
                return channel == IssuanceChannel.Integrator ? EttnStatus.LocalDraft : EttnStatus.Pending;
            case DocumentStatus.Transmitting or DocumentStatus.InDoubt:
                return EttnStatus.Pending;
            case DocumentStatus.Sent or DocumentStatus.Acknowledged or DocumentStatus.Delivered or DocumentStatus.Accepted
                or DocumentStatus.Cancelled or DocumentStatus.Objected:
                break;
            default:
                return EttnStatus.LocalDraft;
        }

        if (environment == GibPortalEnvironment.Test || providerReference?.StartsWith("SBX-", StringComparison.OrdinalIgnoreCase) == true) return EttnStatus.Test;
        if (channel != IssuanceChannel.Integrator) return evidenceVerified ? EttnStatus.Verified : EttnStatus.Pending;
        return status == DocumentStatus.Sent || string.IsNullOrWhiteSpace(providerReference) ? EttnStatus.Pending : EttnStatus.Verified;
    }

    public static bool IsKnownToGib(EttnStatus status) => status is not (EttnStatus.LocalDraft or EttnStatus.Rejected);

    public static string Label(EttnStatus status) => status switch
    {
        EttnStatus.PortalDraft => "GİB portal taslağı, imza bekliyor",
        EttnStatus.Pending => "GİB onayı bekleniyor",
        EttnStatus.Test => "Test ortamı, mali değeri yok",
        EttnStatus.Verified => "GİB tarafından doğrulandı",
        EttnStatus.Rejected => "Reddedildi",
        _ => "GİB’e iletilmedi",
    };

    public static string Display(Guid uuid, EttnStatus status) => status == EttnStatus.Verified ? uuid.ToString("D")
        : IsKnownToGib(status) ? $"{uuid:D} ({Label(status)})" : Label(status);
}
