using System.Collections.Concurrent;
using System.Text;

namespace GIBFramework.Infrastructure.Providers;

public sealed class SandboxEDocumentProvider(ProviderOptions options, IClock clock) : IEDocumentProvider
{
    private readonly ConcurrentDictionary<(Guid Tenant, Guid Ettn), SandboxDocument> _documents = new();

    public string Name => "Sandbox";

    public int SendCount(Guid tenantId, Guid ettn) => _documents.TryGetValue((tenantId, ettn), out var d) ? d.SendCount : 0;

    public Task<TaxpayerLookupResult> LookupTaxpayerAsync(string taxId, CancellationToken cancellationToken)
    {
        var registered = options.SandboxRegisteredTaxpayers.Contains(taxId, StringComparer.Ordinal);
        return Task.FromResult(new TaxpayerLookupResult(
            taxId,
            registered,
            null,
            registered ? [$"urn:mail:defaultpk@{taxId}.sandbox"] : [],
            registered ? new DateOnly(2020, 1, 1) : null,
            Name));
    }

    public Task<SendResult> SendAsync(SendRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = Encoding.UTF8.GetString(request.SignedUbl);
        var raw = Encoding.UTF8.GetBytes($"SANDBOX SEND ettn={request.Ettn} no={request.DocumentNumber} type={request.DocumentType} bytes={request.SignedUbl.Length}");

        if (body.Contains("SANDBOX:REJECT", StringComparison.Ordinal))
        {
            return Task.FromResult(new SendResult(SendOutcome.Rejected, null, "Sandbox: belge reddedildi (test senaryosu).", raw, Encoding.UTF8.GetBytes("REJECTED")));
        }

        var doc = _documents.AddOrUpdate(
            (request.TenantId, request.Ettn),
            _ => new SandboxDocument(request.DocumentType, "SBX-" + request.Ettn.ToString("N")[..12].ToUpperInvariant(), ProviderDocumentState.Sent, 1),
            (_, existing) => existing with { SendCount = existing.SendCount + 1 });

        if (body.Contains("SANDBOX:TIMEOUT", StringComparison.Ordinal))
        {
            return Task.FromResult(new SendResult(SendOutcome.Unknown, null, "Sandbox: yanıt zaman aşımına uğradı (belge sağlayıcıya ulaştı).", raw, []));
        }

        return Task.FromResult(new SendResult(SendOutcome.Accepted, doc.Reference, "Sandbox: alındı.", raw, Encoding.UTF8.GetBytes("ACCEPTED " + doc.Reference)));
    }

    public Task<ProviderStatusResult> GetStatusAsync(Guid tenantId, Guid ettn, GibConnection? connection, CancellationToken cancellationToken)
    {
        if (!_documents.TryGetValue((tenantId, ettn), out var doc))
        {
            return Task.FromResult(new ProviderStatusResult(ProviderDocumentState.NotFound, null, "Sandbox: belge yok.", clock.UtcNow));
        }

        if (doc.State == ProviderDocumentState.Sent)
        {
            doc = _documents[(tenantId, ettn)] = doc with { State = ProviderDocumentState.Delivered };
        }

        return Task.FromResult(new ProviderStatusResult(doc.State, doc.Reference, null, clock.UtcNow));
    }

    public Task<ProviderCancellationResult> CancelArchiveInvoiceAsync(Guid tenantId, Guid ettn, string reason, CancellationToken cancellationToken)
    {
        if (!_documents.TryGetValue((tenantId, ettn), out var doc) || doc.DocumentType != EDocumentType.EArsiv)
        {
            return Task.FromResult(new ProviderCancellationResult(false, null, "Sandbox: iptal edilecek e-Arşiv belgesi yok."));
        }

        _documents[(tenantId, ettn)] = doc with { State = ProviderDocumentState.Cancelled };
        return Task.FromResult(new ProviderCancellationResult(true, doc.Reference + "-C", "Sandbox: iptal edildi."));
    }

    private sealed record SandboxDocument(EDocumentType DocumentType, string Reference, ProviderDocumentState State, int SendCount);
}

public sealed class GibDirectProvider(GibDirectSoapClient soapClient, ProviderOptions options, IClock clock, Services.Ubl.UblValidator? validator = null) : IEDocumentProvider
{
    private const string DisabledMessage =
        "Resmî GİB doğrudan entegrasyonu bu sunucuda kapalı (Providers:GibDirectEnabled=false). Açmak için GİB doğrudan entegrasyon onayı, Ek-3 test kabulü, statik IP ve mali mühür gerekir.";

    public string Name => "GibDirect";

    /// <summary>
    /// Resmî doğrudan entegrasyonda mükellef listesi tek tek sorgulanmaz; imzalı kullanıcı listesi dosyası
    /// (EFatura:DirectoryPath) EFaturaDirectory tarafından yüklenir.
    /// </summary>
    public Task<TaxpayerLookupResult> LookupTaxpayerAsync(string taxId, CancellationToken cancellationToken) =>
        throw new ForbiddenOperationException("PROVIDER_OPERATION_UNSUPPORTED",
            "GİB doğrudan entegrasyon servisinde tekil mükellef sorgusu yoktur; güncel GİB kullanıcı listesini yükleyin.");

    public async Task<SendResult> SendAsync(SendRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureEnabled();

        if (request.DocumentType != EDocumentType.EFatura)
        {
            return request.Connection is { DocumentType: EDocumentType.EArsiv }
                ? new SendResult(SendOutcome.Accepted, request.Ettn.ToString("D"), "Belge düzenlendi; GİB'e günlük e-Arşiv raporuyla bildirilecek.", [], [])
                : NotSent("Etkin ve varsayılan bir 'GİB Doğrudan e-Arşiv' bağlantı profili yok; belge düzenlenmedi.");
        }

        if (request.Connection is not { } connection)
        {
            return NotSent("Etkin ve varsayılan bir 'GİB Doğrudan e-Fatura' bağlantı profili yok; belge gönderilmedi.");
        }

        if (string.IsNullOrWhiteSpace(request.CustomerAlias))
        {
            return NotSent("Alıcının GİB posta kutusu etiketi bilinmiyor; belge gönderilmedi.");
        }

        var (senderTaxId, receiverTaxId) = ReadParties(request.SignedUbl);
        var (zipName, zipBytes, md5, envelope) = GibDirectSoapClient.PackageSenderEnvelope(
            request.Ettn, senderTaxId, connection.SenderAlias, receiverTaxId, request.CustomerAlias.Trim(), request.SignedUbl, clock.UtcNow);
        var issues = validator?.ValidateEnvelope(envelope) ?? [];
        if (issues.Count > 0)
        {
            return NotSent("Gönderim zarfı GİB kurallarından geçemedi; belge gönderilmedi. " + string.Join(" | ", issues.Select(i => i.Message)));
        }

        var res = await soapClient.SendDocumentAsync(connection.Environment, request.Ettn.ToString("D"), zipName, zipBytes, md5, connection.Endpoint, cancellationToken);
        var message = res.FaultMessage is { } fault ? $"GİB {res.FaultCode}: {fault}" : res.Message;
        return new SendResult(res.Outcome, res.Outcome == SendOutcome.Rejected ? null : res.EnvelopeId, message, res.RawRequest, res.RawResponse);
    }

    public async Task<ProviderStatusResult> GetStatusAsync(Guid tenantId, Guid ettn, GibConnection? connection, CancellationToken cancellationToken)
    {
        EnsureEnabled();
        if (connection is null)
        {
            return new ProviderStatusResult(ProviderDocumentState.Unknown, null, "Belgenin gönderildiği GİB bağlantısı kayıtlı değil.", clock.UtcNow);
        }

        var res = await soapClient.GetApplicationResponseAsync(connection.Environment, ettn.ToString("D"), connection.Endpoint, cancellationToken);
        var message = res.ResponseCode is null ? res.Description : $"GİB {res.ResponseCode}: {res.Description}";
        return new ProviderStatusResult(res.MappedState, res.Found ? res.EnvelopeId : null, message, clock.UtcNow);
    }

    public Task<ProviderCancellationResult> CancelArchiveInvoiceAsync(Guid tenantId, Guid ettn, string reason, CancellationToken cancellationToken) =>
        Task.FromResult(new ProviderCancellationResult(true, ettn.ToString("D"), "İptal kaydedildi; GİB'e günlük e-Arşiv raporundaki faturaIptal kaydıyla bildirilecek."));

    private static SendResult NotSent(string message) => new(SendOutcome.Rejected, null, message, [], []);

    private void EnsureEnabled()
    {
        if (!options.GibDirectEnabled)
        {
            throw new ForbiddenOperationException("GIB_DIRECT_NOT_ENABLED", DisabledMessage);
        }
    }

    private static (string Sender, string Receiver) ReadParties(byte[] signedUbl)
    {
        using var stream = new MemoryStream(signedUbl);
        var summary = Services.Ubl.UblInvoiceReader.Read(Services.Ubl.UblInvoiceReader.LoadSecure(stream));
        return (summary.Supplier.TaxId ?? throw new ValidationFailedException("XML_INVOICE_INCOMPLETE", "İmzalı faturada satıcı VKN/TCKN yok.", []),
            summary.Customer.TaxId ?? throw new ValidationFailedException("XML_INVOICE_INCOMPLETE", "İmzalı faturada alıcı VKN/TCKN yok.", []));
    }
}

public sealed class ProviderRegistry
{
    private readonly Dictionary<string, IEDocumentProvider> _providers;
    private readonly ProviderOptions _options;

    public ProviderRegistry(IEnumerable<IEDocumentProvider> providers, ProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _providers = providers.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

        if (options.PortalOnly || !_providers.ContainsKey("Sandbox"))
        {
            Active = _providers["GibDirect"];
            return;
        }

        if (string.Equals(options.Active, "GibDirect", StringComparison.OrdinalIgnoreCase) && !options.GibDirectEnabled)
        {
            throw new InvalidOperationException("GibDirect sağlayıcısı GibDirectEnabled=false iken seçilemez.");
        }

        Active = _providers.TryGetValue(options.Active, out var active)
            ? active
            : throw new InvalidOperationException($"Tanımsız sağlayıcı: {options.Active}");
    }

    public IEDocumentProvider Active { get; }
    /// <summary>Uygulamanın kendisi imzalayıp gönderebiliyor mu? Değilse belge resmî portalda düzenlenip imzalı XML'i içe aktarılır.</summary>
    public bool IntegratorAvailable => Active is not GibDirectProvider || _options.GibDirectEnabled;

    public void RequireIntegrator(EDocumentType? documentType = null)
    {
        if (!IntegratorAvailable)
        {
            throw new ProviderUnavailableException("Bu sunucuda uygulama içi imza ve GİB gönderimi kapalı. Belgeyi resmî GİB portalında düzenleyip imzalı XML dosyasını içe aktarın.");
        }

        if (Active is GibDirectProvider && documentType is { } type && type is not (EDocumentType.EFatura or EDocumentType.EArsiv))
        {
            throw new ForbiddenOperationException("PROVIDER_OPERATION_UNSUPPORTED", "Bu belge türü GİB doğrudan entegrasyonunda desteklenmiyor.");
        }
    }

    public IReadOnlyCollection<string> Names => _providers.Keys;
}
