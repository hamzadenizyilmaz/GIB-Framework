using GIBFramework.Base.Extensions;
using System.Text;
using System.Xml;
using GIBFramework.DAL;
using GIBFramework.DAL.Catalog;
using GIBFramework.DAL.Invoices;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.Providers;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Evidence;
using GIBFramework.Services.Compliance;
using GIBFramework.Services.Qr;
using GIBFramework.Services.Tax;
using GIBFramework.Services.Ubl;

namespace GIBFramework.Services.Invoices;

public sealed record Actor(string UserId, bool IsSystem)
{
    public static Actor System { get; } = new("system", true);
}

public sealed record CustomerCardOptions(bool Save, bool? IsEFaturaRegistered);
public sealed record InvoiceOrderLink(Guid IntegrationId, string ExternalId, decimal? ExpectedTotal);

public sealed partial class InvoiceService(
    SqlConnectionFactory connections,
    IInvoiceRepository invoices,
    ITenantRepository tenants,
    IDocumentNumberAllocator numbers,
    IAuditTrail audit,
    ComplianceEngine compliance,
    EFaturaDirectory directory,
    TaxEngine taxes,
    UblInvoiceWriter ublWriter,
    UblValidator ublValidator,
    QrCodeService qr,
    IXmlSigner signer,
    IEvidenceVault vault,
    ProviderRegistry providers,
    ICustomerRepository customers,
    DAL.Messaging.OutboxEventRepository events,
    DAL.Messaging.IntegrationRepository integrationOrders,
    Infrastructure.Background.WorkerWakeup wakeup,
    ITenantContext context,
    IClock clock,
    WorkflowOptions workflow,
    Services.Auth.DemoOptions demo,
    ProviderOptions providerOptions,
    WorkerOptions workerOptions,
    Services.Providers.GibConnectionResolver gibConnections,
    Services.EArchive.EArchiveLinkPolicy reportLinks,
    ILogger<InvoiceService> logger)
{
    private const string SignedStage = "signed";
    private const string DraftSeriesKind = "Draft";
    private const string DraftSeriesPrefix = "TSL";

    public async Task<(Invoice Invoice, bool Created)> CreateDraftAsync(
        Invoice draft, string? idempotencyKey, CancellationToken ct, CustomerCardOptions? customerCard = null, InvoiceOrderLink? order = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var (tenantId, actor) = Who();
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100)
        {
            throw new ValidationFailedException("IDEMPOTENCY_KEY_REQUIRED", $"'{GibFrameworkHeaders.IdempotencyKey}' başlığı zorunludur (en fazla 100 karakter).", []);
        }

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        if (await invoices.GetByIdempotencyKeyAsync(conn, tenantId, idempotencyKey, ct) is { } existing)
        {
            if (!IsSameIdempotentPayload(existing, draft))
            {
                throw new ConflictException(
                    "IDEMPOTENCY_CONFLICT",
                    "Aynı Idempotency-Key başlığı farklı fatura içeriğiyle kullanılamaz (GIBF-INV-002). Yeni bir anahtar ile deneyin.");
            }

            await EnsureOrderLinkAsync(conn, existing, order, ct);
            return (existing, false);
        }

        var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Kiracı bulunamadı.");
        if (!tenant.IsActive)
        {
            throw new ForbiddenOperationException("TENANT_INACTIVE", "Kiracı pasif durumda.");
        }

        if (!TaxIdentifier.TryParse(draft.Customer.TaxId, out _, out var idError))
        {
            throw new ValidationFailedException("CUSTOMER_TAX_ID", "Alıcı VKN/TCKN geçersiz.", [idError.Message]);
        }

        draft.Supplier = JsonDefaults.Deserialize<InvoiceParty>(JsonDefaults.Serialize(tenant.Profile));

        var now = clock.UtcNow;
        draft.Id = Guid.CreateVersion7(now);
        draft.TenantId = tenantId;
        draft.Uuid = Guid.NewGuid();
        draft.Status = DocumentStatus.Draft;
        draft.IdempotencyKey = idempotencyKey;
        draft.AccessCode ??= AccessCode.New();
        draft.CreatedBy = actor.UserId;
        draft.CreatedAt = now;
        draft.UpdatedAt = now;
        if (draft.IssueDate == default)
        {
            draft.IssueDate = clock.TurkeyToday;
        }

        if (draft.IssueTime == default)
        {
            var local = clock.TurkeyNow;
            draft.IssueTime = new TimeOnly(local.Hour, local.Minute, local.Second);
        }

        var taxIssues = taxes.Calculate(draft);
        if (taxIssues.Count > 0)
        {
            throw new ValidationFailedException("INVOICE_TAX", "Vergi hesaplaması doğrulanamadı.", [.. taxIssues.Select(i => $"{i.Code}: {i.Message}")]);
        }
        if (order?.ExpectedTotal is { } expected && draft.Totals.PayableAmount != TaxEngine.Round(expected))
            throw new ValidationFailedException("INTEGRATION_TOTAL_MISMATCH", "Kaynak toplamı ile hesaplanan fatura toplamı uyuşmuyor.",
                [$"Kaynak: {expected:F2}, hesaplanan: {draft.Totals.PayableAmount:F2} {draft.Currency}"]);

        await ResolveCustomerAsync(draft, actor, customerCard, ct);
        ApplyDecision(draft, compliance.Evaluate(draft.ToComplianceContext()));
        if (draft.DocumentType == EDocumentType.PaperInvoice)
        {
            throw new ValidationFailedException(
                "INVOICE_PAPER",
                "Bu işlem için elektronik belge zorunluluğu doğmuyor ve satıcı e-Arşiv kullanıcısı değil; GIB Framework yalnızca e-Belge düzenler.",
                draft.Decision!.Explanation);
        }

        try
        {
            // Taslak numarası resmî değildir, boşluk bırakabilir: ayrı işlemde alınır ki eşzamanlı kayıtlar birbirini beklemesin.
            var numbering = await connections.BeginAsync(conn, ct);
            await using (numbering.Transaction)
            {
                draft.DraftNumber = (await numbers.AllocateAsync(new DocumentSeriesKey(tenantId, DraftSeriesKind, DraftSeriesPrefix, draft.IssueDate.Year), conn, numbering.Transaction, ct)).Value;
                await numbering.Transaction.CommitAsync(ct);
            }

            await using var scope = await connections.BeginAsync(conn, ct);
            await using var transaction = scope.Transaction;
            await invoices.InsertAsync(draft, scope, ct);
            if (order is not null)
                await integrationOrders.LinkOrderAsync(scope, order.IntegrationId, order.ExternalId, tenantId, draft.Id, now, ct);
            await invoices.AddHistoryAsync(scope, draft, null, actor.UserId, "Taslak oluşturuldu", ct);
            await PublishAsync(scope, draft, InvoiceEvents.Created, null, actor, null, ct);
            await AuditAsync(scope, tenantId, actor, "INVOICE_CREATED", draft, new { draft.DocumentType, draft.Totals.PayableAmount, decision = draft.Decision!.DecisionId }, ct);
            await scope.Transaction.CommitAsync(ct);
            wakeup.PulseMessaging();
            return (draft, true);
        }
        catch (ConflictException ex) when (ex.Code == "INVOICE_DUPLICATE")
        {
            await conn.DisposeAsync();
            await using var again = await connections.OpenForTenantAsync(tenantId, ct);
            var winner = await invoices.GetByIdempotencyKeyAsync(again, tenantId, idempotencyKey, ct);
            if (winner is null)
            {
                throw;
            }

            if (!IsSameIdempotentPayload(winner, draft))
            {
                throw new ConflictException(
                    "IDEMPOTENCY_CONFLICT",
                    "Aynı Idempotency-Key başlığı farklı fatura içeriğiyle kullanılamaz (GIBF-INV-002). Yeni bir anahtar ile deneyin.");
            }

            await EnsureOrderLinkAsync(again, winner, order, ct);
            return (winner, false);
        }
    }

    internal static bool IsSameIdempotentPayload(Invoice existing, Invoice incoming)
    {
        if (!string.Equals(existing.Customer.TaxId?.Trim(), incoming.Customer.TaxId?.Trim(), StringComparison.Ordinal))
            return false;
        if (!string.Equals(existing.Currency?.Trim(), incoming.Currency?.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;
        if (existing.TypeCode != incoming.TypeCode)
            return false;
        // ApplyDecision, e-Arşiv alıcısında varsayılan TEMELFATURA profilini EARSIVFATURA'ya dönüştürür;
        // aynı webhook/istek tekrarında bu yönlendirme farkı payload çakışması sayılmamalıdır.
        var autoRoutedEArchive = existing.Profile == InvoiceProfile.EARSIVFATURA
            && incoming.Profile == InvoiceProfile.TEMELFATURA
            && existing.DocumentType == EDocumentType.EArsiv;
        if (existing.Profile != incoming.Profile && !autoRoutedEArchive)
            return false;
        if (existing.OrderId is not null && incoming.OrderId is not null && existing.OrderId != incoming.OrderId)
            return false;
        if (JsonDefaults.Serialize(existing.InternetSale) != JsonDefaults.Serialize(incoming.InternetSale))
            return false;
        if (existing.Lines.Count != incoming.Lines.Count)
            return false;

        for (var i = 0; i < existing.Lines.Count; i++)
        {
            var a = existing.Lines[i];
            var b = incoming.Lines[i];
            if (!string.Equals(a.Name?.Trim(), b.Name?.Trim(), StringComparison.Ordinal)
                || a.Quantity != b.Quantity
                || !string.Equals(a.UnitCode?.Trim(), b.UnitCode?.Trim(), StringComparison.OrdinalIgnoreCase)
                || a.UnitPrice != b.UnitPrice
                || a.VatRate != b.VatRate
                || a.DiscountAmount != b.DiscountAmount
                || !string.Equals(a.VatExemptionCode?.Trim(), b.VatExemptionCode?.Trim(), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(a.WithholdingCode?.Trim(), b.WithholdingCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    public async Task<Invoice> UpdateDraftAsync(
        Guid id,
        Invoice changes,
        CancellationToken ct,
        CustomerCardOptions? customerCard = null,
        bool updateDespatch = true,
        DateTimeOffset? expectedUpdatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var (tenantId, actor) = Who();

        var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Kiracı bulunamadı.");
        if (!tenant.IsActive)
        {
            throw new ForbiddenOperationException("TENANT_INACTIVE", "Kiracı pasif durumda.");
        }

        if (!TaxIdentifier.TryParse(changes.Customer.TaxId, out _, out var idError))
        {
            throw new ValidationFailedException("CUSTOMER_TAX_ID", "Alıcı VKN/TCKN geçersiz.", [idError.Message]);
        }

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var existing = await LoadForUpdateAsync(scope, tenantId, id, ct);
        if (existing.Status != DocumentStatus.Draft)
        {
            throw new DomainException("INVOICE_EDIT_LOCKED", $"Yalnızca Taslak (Draft) durumundaki faturalar düzenlenebilir (mevcut: {existing.Status}).");
        }
        if (expectedUpdatedAt is { } expected && existing.UpdatedAt != expected)
        {
            throw new ConflictException("INVOICE_CONCURRENCY", "Taslak siz düzenlerken değişti. Güncel taslağı açıp değişikliğinizi yeniden girin.");
        }

        existing.Supplier = JsonDefaults.Deserialize<InvoiceParty>(JsonDefaults.Serialize(tenant.Profile));
        existing.Customer = changes.Customer;
        existing.DeliveryDate = changes.DeliveryDate;
        existing.Profile = changes.Profile;
        existing.TypeCode = changes.TypeCode;
        existing.Currency = changes.Currency;
        existing.ExchangeRate = changes.ExchangeRate;
        existing.Lines = changes.Lines;
        existing.Notes = changes.Notes;
        if (updateDespatch) existing.DespatchRequired = changes.DespatchRequired;
        existing.DespatchNumber = changes.DespatchNumber;
        if (updateDespatch || changes.DespatchDate.HasValue) existing.DespatchDate = changes.DespatchDate;
        if (existing.OrderNumber != changes.OrderNumber) existing.OrderDate = null;
        existing.OrderNumber = changes.OrderNumber;
        existing.DeliveryMode = changes.DeliveryMode;
        existing.CargoCarrierCode = changes.CargoCarrierCode;
        existing.CargoCarrierName = changes.CargoCarrierName;
        existing.CargoCarrierTaxId = changes.CargoCarrierTaxId;
        existing.CargoTrackingNumber = changes.CargoTrackingNumber;
        existing.SendingType = changes.SendingType;
        existing.InternetSale = changes.InternetSale;
        existing.LastError = null;
        existing.UpdatedAt = clock.UtcNow;

        var taxIssues = taxes.Calculate(existing);
        if (taxIssues.Count > 0)
        {
            throw new ValidationFailedException("INVOICE_TAX", "Vergi hesaplaması doğrulanamadı.", [.. taxIssues.Select(i => $"{i.Code}: {i.Message}")]);
        }

        await ResolveCustomerAsync(existing, actor, customerCard, ct);
        ApplyDecision(existing, compliance.Evaluate(existing.ToComplianceContext()));
        if (existing.DocumentType == EDocumentType.PaperInvoice)
        {
            throw new ValidationFailedException(
                "INVOICE_PAPER",
                "Bu işlem için elektronik belge zorunluluğu doğmuyor ve satıcı e-Arşiv kullanıcısı değil; GIB Framework yalnızca e-Belge düzenler.",
                existing.Decision!.Explanation);
        }

        await invoices.UpdateAsync(existing, scope, ct);
        await invoices.AddHistoryAsync(scope, existing, DocumentStatus.Draft, actor.UserId, "Taslak güncellendi", ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_DRAFT_UPDATED", existing, new { existing.DocumentType, existing.TypeCode, existing.Totals.PayableAmount }, ct);
        await scope.Transaction.CommitAsync(ct);
        return existing;
    }

    public async Task<Invoice> AssignCargoMetadataAsync(
        Guid invoiceId,
        Guid? shipmentId,
        string? carrierCode,
        string? carrierName,
        string? carrierTaxId,
        string? trackingNumber,
        CancellationToken ct)
    {
        var (tenantId, _) = Who();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        var invoice = await invoices.GetAsync(conn, tenantId, invoiceId, ct)
            ?? throw new NotFoundException("Fatura bulunamadı.");
        if (invoice.IsContentLocked)
            return invoice;

        invoice.DeliveryMode ??= "Cargo";
        invoice.CargoShipmentId = shipmentId ?? invoice.CargoShipmentId;
        invoice.CargoCarrierCode = carrierCode ?? invoice.CargoCarrierCode;
        invoice.CargoCarrierName = carrierName ?? invoice.CargoCarrierName;
        invoice.CargoCarrierTaxId = carrierTaxId ?? invoice.CargoCarrierTaxId;
        invoice.CargoTrackingNumber = trackingNumber ?? invoice.CargoTrackingNumber;
        invoice.UpdatedAt = clock.UtcNow;

        await using var scope = await connections.BeginAsync(conn, ct);
        await invoices.UpdateAsync(invoice, scope, ct);
        await scope.Transaction.CommitAsync(ct);
        return invoice;
    }

    private async Task EnsureOrderLinkAsync(Microsoft.Data.SqlClient.SqlConnection conn, Invoice invoice, InvoiceOrderLink? order, CancellationToken ct)
    {
        if (order is null) return;
        await using var scope = await connections.BeginAsync(conn, ct);
        await using var transaction = scope.Transaction;
        await integrationOrders.LinkOrderAsync(scope, order.IntegrationId, order.ExternalId, invoice.TenantId, invoice.Id, clock.UtcNow, ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<Invoice> SubmitAsync(Guid id, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        Require(invoice, DocumentStatus.Draft);

        await TransitionAsync(scope, invoice, DocumentStatus.Validating, actor, null, ct);
        var problems = taxes.Calculate(invoice).Select(i => $"{i.Code}: {i.Message}").ToList();
        await EnsureCurrentRouteAsync(invoice, ct);
        ApplyDecision(invoice, compliance.Evaluate(invoice.ToComplianceContext()));
        var decision = invoice.Decision!;
        problems.AddRange(decision.Findings.Where(f => f.Blocking).Select(f => $"{f.Code}: {f.Message}"));
        if (invoice.DocumentType is EDocumentType.Undetermined or EDocumentType.PaperInvoice)
        {
            problems.Add($"COMPLIANCE-DOCUMENT-TYPE: Belge türü '{invoice.DocumentType}' ile düzenlenemez.");
        }

        if (problems.Count > 0)
        {
            invoice.LastError = string.Join(" | ", problems);
            await TransitionAsync(scope, invoice, DocumentStatus.Draft, actor, "Doğrulama başarısız", ct);
            await AuditAsync(scope, tenantId, actor, "INVOICE_VALIDATION_FAILED", invoice, new { problems }, ct, "Failure");
            await scope.Transaction.CommitAsync(ct);
            throw new ValidationFailedException("INVOICE_VALIDATION", "Fatura doğrulamadan geçemedi; taslağa geri alındı.", problems);
        }

        invoice.LastError = null;
        await TransitionAsync(scope, invoice, DocumentStatus.Validated, actor, $"Uyum kararı: {decision.Validation}", ct);
        await TransitionAsync(scope, invoice, DocumentStatus.AwaitingApproval, actor, null, ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_SUBMITTED", invoice, new { decision.DocumentType, decision.Validation, decision.RuleVersions }, ct);
        await scope.Transaction.CommitAsync(ct);
        return invoice;
    }

    public async Task<Invoice> ApproveAsync(Guid id, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        Require(invoice, DocumentStatus.AwaitingApproval);

        if (workflow.RequireMakerChecker
            && !demo.IsVisitorTenant(tenantId)
            && string.Equals(invoice.CreatedBy, actor.UserId, StringComparison.OrdinalIgnoreCase)
            && !context.Roles.Any(r => workflow.SelfApprovalRoles.Contains(r, StringComparer.Ordinal)))
        {
            throw new ForbiddenOperationException("MAKER_CHECKER", "Faturayı oluşturan kullanıcı aynı faturayı onaylayamaz (dört göz ilkesi).");
        }

        await EnsureCurrentRouteAsync(invoice, ct);
        invoice.ApprovedBy = actor.UserId;
        invoice.ApprovedAt = clock.UtcNow;
        await TransitionAsync(scope, invoice, DocumentStatus.Approved, actor, null, ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_APPROVED", invoice,
            new { selfApproval = string.Equals(invoice.CreatedBy, actor.UserId, StringComparison.OrdinalIgnoreCase) }, ct);
        await scope.Transaction.CommitAsync(ct);
        wakeup.PulseMessaging();
        return invoice;
    }

    public async Task<Invoice> RejectAsync(Guid id, string reason, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        Require(invoice, DocumentStatus.AwaitingApproval);

        invoice.LastError = "Onaylanmadı: " + reason;
        await TransitionAsync(scope, invoice, DocumentStatus.Draft, actor, reason, ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_APPROVAL_REJECTED", invoice, new { reason }, ct);
        await scope.Transaction.CommitAsync(ct);
        return invoice;
    }

    public async Task<Invoice> SignAsync(Guid id, CancellationToken ct)
    {
        providers.RequireIntegrator();
        var (tenantId, actor) = Who();
        await using var signingLock = await connections.AcquireTenantLockAsync(tenantId, $"invoice-sign:{id:N}", ct);
        Invoice invoice;

        await using (var conn = await connections.OpenForTenantAsync(tenantId, ct))
        {
            await using var scope = await connections.BeginAsync(conn, ct);
            invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
            if (invoice.Status == DocumentStatus.Signing && invoice.IssuanceChannel == IssuanceChannel.Integrator)
            {
                await TransitionAsync(scope, invoice, DocumentStatus.Approved, actor, "Kesilen yerel imza işlemi yeniden başlatıldı.", ct);
            }
            Require(invoice, DocumentStatus.Approved);
            providers.RequireIntegrator(invoice.DocumentType);
            await EnsureCurrentRouteAsync(invoice, ct);
            // Belge numarası ayrılmadan önce denetlenir; yanlış sertifika numara boşluğu bırakmaz.
            signer.EnsureCertificateBelongsTo(invoice.Supplier.TaxId);
            await EnsureEArchiveReadyAsync(invoice, conn, scope.Transaction, ct);
            invoice.AccessCode ??= AccessCode.New();
            if (invoice.DocumentNumber is null)
            {
                var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Kiracı bulunamadı.");
                var prefix = (invoice.DocumentType == EDocumentType.EFatura ? tenant.EFaturaPrefix
                    : invoice.InternetSale is null ? tenant.EArsivPrefix
                    : tenant.EArsivInternetPrefix ?? throw new ValidationFailedException(
                        "EARSIV_INTERNET_PREFIX_REQUIRED",
                        "İnternet satışlarında ayrı bir e-Arşiv serisi kullanılır. Firma bilgilerinden internet satış serisini tanımlayıp yeniden imzalayın.",
                        [])).Trim().ToUpperInvariant();
                if (prefix is "TSL" or "GIB")
                {
                    throw new ValidationFailedException(
                        "INVOICE_PREFIX_RESERVED",
                        "GİB e-Arşiv Teknik Kılavuzu (v1.19, Bölüm 6) gereği 'GIB' birim kodu yalnızca GİB Portal tarafından kullanılabilir; 'TSL' ise taslak önekidir. Firma ayarlarından farklı bir 3 haneli seri tanımlayın.",
                        []);
                }
                var number = await numbers.AllocateAsync(
                    new DocumentSeriesKey(tenantId, invoice.DocumentType.ToString(), prefix, invoice.IssueDate.Year), conn, scope.Transaction, ct);
                invoice.DocumentNumber = number.Value;
            }

            await TransitionAsync(scope, invoice, DocumentStatus.Signing, actor, $"Belge no: {invoice.DocumentNumber}", ct);
            await AuditAsync(scope, tenantId, actor, "INVOICE_NUMBER_ASSIGNED", invoice, new { invoice.DocumentNumber }, ct);
            await scope.Transaction.CommitAsync(ct);
        }

        try
        {
            var ubl = ublWriter.Write(invoice);
            var unsigned = ToBytes(ubl);
            var qrPayload = qr.BuildPayload(invoice);
            signer.Sign(ubl, UblInvoiceWriter.SignatureId(invoice.Uuid));
            var signedBytes = ToBytes(ubl);

            using var signedStream = new MemoryStream(signedBytes);
            var reloaded = UblInvoiceReader.LoadSecure(signedStream);
            var verification = signer.Verify(reloaded);
            var validationIssues = ublValidator.Validate(reloaded, requireSignature: true)
                .Where(i => i.Severity == FindingSeverity.Error)
                .ToList();
            var problems = validationIssues
                .Select(i => $"{i.Code}: {i.Message}")
                .ToList();
            if (!verification.IsValid)
            {
                problems.Add("SIGNATURE: " + verification.Problem);
            }

            if (problems.Count > 0)
            {
                var onlySchematron = verification.IsValid
                    && validationIssues.Count > 0
                    && validationIssues.All(i => i.Code.StartsWith("UBL-SCHEMATRON", StringComparison.OrdinalIgnoreCase));
                throw new ValidationFailedException(
                    onlySchematron ? "UBL_SCHEMATRON_FAILED" : "UBL_INVALID",
                    onlySchematron
                        ? "İmzalı UBL belgesi GİB Schematron iş kurallarından geçemedi."
                        : "İmzalı UBL belgesi doğrulanamadı.",
                    problems);
            }

            var manifest = await vault.StoreAsync(
                tenantId,
                invoice.Id,
                invoice.IssueDate.Year,
                SignedStage,
                [
                    new EvidenceItem("invoice.json", "application/json", JsonDefaults.SerializeToUtf8(invoice, indented: true)),
                    new EvidenceItem("decision.json", "application/json", JsonDefaults.SerializeToUtf8(invoice.Decision, indented: true)),
                    new EvidenceItem("unsigned.xml", "application/xml", unsigned),
                    new EvidenceItem("signed.xml", "application/xml", signedBytes),
                    new EvidenceItem("qr.json", "application/json", Encoding.UTF8.GetBytes(qrPayload)),
                    new EvidenceItem("qr.png", "image/png", qr.RenderPng(qrPayload)),
                ],
                RetentionClass.VukDocument,
                ct);

            await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
            await using var scope = await connections.BeginAsync(conn, ct);
            invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
            Require(invoice, DocumentStatus.Signing);
            invoice.SignedXmlSha256 = Hashing.Sha256Hex(signedBytes);
            invoice.SignedBy = actor.UserId;
            invoice.SignedAt = clock.UtcNow;
            invoice.LastError = null;
            await TransitionAsync(scope, invoice, DocumentStatus.Signed, actor, null, ct);
            await TransitionAsync(scope, invoice, DocumentStatus.Queued, actor, null, ct);
            await AuditAsync(scope, tenantId, actor, "INVOICE_SIGNED", invoice, new
            {
                invoice.DocumentNumber,
                invoice.SignedXmlSha256,
                manifest.ManifestHash,
                signer = verification.SignerSubject,
                qrStandard = QrCodeService.StandardVersion,
            }, ct);
            await scope.Transaction.CommitAsync(ct);
            wakeup.PulseDispatcher();
            wakeup.PulseMessaging();
            return invoice;
        }
        catch (Exception ex)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await using var conn = await connections.OpenForTenantAsync(tenantId, deadline.Token);
            await using var scope = await connections.BeginAsync(conn, deadline.Token);
            var current = await LoadForUpdateAsync(scope, tenantId, id, deadline.Token);
            if (current.Status == DocumentStatus.Signing)
            {
                current.LastError = ex.Message;
                await TransitionAsync(scope, current, DocumentStatus.Approved, actor, "İmza başarısız", deadline.Token);
                await AuditAsync(scope, tenantId, actor, "INVOICE_SIGN_FAILED", current, null, deadline.Token, "Failure", ex.Message);
                await scope.Transaction.CommitAsync(deadline.Token);
            }

            throw;
        }
    }

    public Task<Invoice> TransmitAsync(Guid id, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        return TransmitAsync(tenantId, id, actor, ct);
    }

    public async Task<Invoice> TransmitAsync(Guid tenantId, Guid id, Actor actor, CancellationToken ct)
    {
        providers.RequireIntegrator();
        ArgumentNullException.ThrowIfNull(actor);
        Invoice invoice;

        await using (var conn = await connections.OpenForTenantAsync(tenantId, ct))
        {
            await using var scope = await connections.BeginAsync(conn, ct);
            invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
            if (invoice.Status != DocumentStatus.Queued)
            {
                await scope.Transaction.RollbackAsync(ct);
                return invoice;
            }

            try
            {
                await EnsureCurrentRouteAsync(invoice, ct);
            }
            catch (Exception ex) when (ex is ValidationFailedException or ConflictException or ForbiddenOperationException or ProviderUnavailableException)
            {
                // Belge kuyrukta kalır; nedeni kullanıcı fatura ekranında görür.
                await scope.Transaction.RollbackAsync(ct);
                await RecordStatusNoteAsync(tenantId, invoice, ex.Message, ct);
                throw;
            }

            if (providers.Active is GibDirectProvider)
            {
                // Yeniden gönderimde ilk bağlantı korunur; profil değişse de belge aynı GİB ortamında izlenir.
                invoice.GibConnection ??= await gibConnections.ResolveAsync(tenantId, invoice.Supplier.TaxId, invoice.DocumentType, ct);
            }

            invoice.TransmittedAt = clock.UtcNow;
            await TransitionAsync(scope, invoice, DocumentStatus.Transmitting, actor, providers.Active.Name, ct);
            await scope.Transaction.CommitAsync(ct);
        }

        var signedXml = await LoadSignedXmlAsync(invoice, ct);
        SendResult result;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(providerOptions.RequestTimeoutSeconds));
            try
            {
                result = await providers.Active.SendAsync(
                    new SendRequest(tenantId, invoice.Id, invoice.Uuid, invoice.DocumentNumber!, invoice.DocumentType, invoice.IdempotencyKey, signedXml, invoice.Customer.Alias, invoice.GibConnection),
                    timeout.Token);
            }
            catch (ProviderUnavailableException ex)
            {
                result = new SendResult(SendOutcome.Rejected, null, ex.Message, [], []);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                result = new SendResult(SendOutcome.Unknown, null, ex.Message, [], []);
            }
        }

        var manifest = await vault.StoreAsync(
            tenantId,
            invoice.Id,
            invoice.IssueDate.Year,
            "transmission",
            [
                new EvidenceItem("provider-request.bin", "application/octet-stream", result.RawRequest),
                new EvidenceItem("provider-response.bin", "application/octet-stream", result.RawResponse),
                new EvidenceItem("outcome.json", "application/json", JsonDefaults.SerializeToUtf8(new
                {
                    provider = providers.Active.Name,
                    result.Outcome,
                    result.ProviderReference,
                    result.Message,
                    at = clock.UtcNow,
                }, indented: true)),
            ],
            RetentionClass.SpecialIntegratorLog,
            CancellationToken.None);

        await using (var conn = await connections.OpenForTenantAsync(tenantId, CancellationToken.None))
        {
            await using var scope = await connections.BeginAsync(conn, CancellationToken.None);
            invoice = await LoadForUpdateAsync(scope, tenantId, id, CancellationToken.None);
            var target = result.Outcome switch
            {
                SendOutcome.Accepted => DocumentStatus.Sent,
                SendOutcome.Rejected => DocumentStatus.Failed,
                _ => DocumentStatus.InDoubt,
            };
            invoice.ProviderReference = result.ProviderReference ?? invoice.ProviderReference;
            invoice.LastError = result.Outcome == SendOutcome.Accepted ? null : result.Message;
            await TransitionAsync(scope, invoice, target, actor, result.Message, CancellationToken.None);
            if (target == DocumentStatus.Sent && invoice.GibConnection is { DocumentType: EDocumentType.EArsiv })
            {
                // e-Arşiv faturası imzayla düzenlenmiş olur ve alıcıya açılır; GİB'e bildirimi ayrı bir günlük rapordur.
                await TransitionAsync(scope, invoice, DocumentStatus.Delivered, actor, "Belge düzenlendi ve alıcıya açıldı.", CancellationToken.None);
            }
            await AuditAsync(scope, tenantId, actor, "INVOICE_TRANSMITTED", invoice, new { provider = providers.Active.Name, result.Outcome, result.ProviderReference, manifest.ManifestHash },
                CancellationToken.None, result.Outcome == SendOutcome.Accepted ? "Success" : "Failure", result.Outcome == SendOutcome.Accepted ? null : result.Message);
            await scope.Transaction.CommitAsync(CancellationToken.None);
        }

        if (result.Outcome == SendOutcome.Unknown)
        {
            Log.InDoubt(logger, invoice.Id, result.Message);
        }

        return invoice;
    }

    public Task<Invoice> RefreshStatusAsync(Guid id, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        return RefreshStatusAsync(tenantId, id, actor, ct);
    }

    public async Task<Invoice> RefreshStatusAsync(Guid tenantId, Guid id, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(actor);
        Invoice invoice;
        await using (var conn = await connections.OpenForTenantAsync(tenantId, ct))
        {
            invoice = await invoices.GetAsync(conn, tenantId, id, ct) ?? throw new NotFoundException("Fatura bulunamadı.");
        }

        if (invoice.IssuanceChannel == IssuanceChannel.GibPortal)
        {
            return invoice;
        }

        if (invoice.Status is not (DocumentStatus.Transmitting or DocumentStatus.InDoubt or DocumentStatus.Sent or DocumentStatus.Acknowledged
            or DocumentStatus.Delivered or DocumentStatus.Accepted or DocumentStatus.Failed))
        {
            return invoice;
        }

        if (invoice.GibConnection is { DocumentType: EDocumentType.EArsiv })
        {
            // Tek faturanın GİB'de durumu yoktur; bildirimin sonucu e-Arşiv raporunda izlenir. Yalnız yarıda kalan yerel düzenleme tamamlanır.
            if (invoice.Status is not (DocumentStatus.Transmitting or DocumentStatus.InDoubt or DocumentStatus.Sent)) return invoice;
        }

        var status = invoice.GibConnection is { DocumentType: EDocumentType.EArsiv }
            ? new ProviderStatusResult(ProviderDocumentState.Delivered, invoice.Uuid.ToString("D"), "Belge düzenlendi ve alıcıya açıldı.", clock.UtcNow)
            : await providers.Active.GetStatusAsync(tenantId, invoice.Uuid, invoice.GibConnection, ct);
        var graceExpired = invoice.UpdatedAt <= clock.UtcNow.AddMinutes(-workerOptions.InDoubtGraceMinutes);
        DocumentStatus? target = status.State switch
        {
            ProviderDocumentState.NotFound when invoice.Status is DocumentStatus.InDoubt or DocumentStatus.Transmitting && graceExpired => DocumentStatus.Failed,
            ProviderDocumentState.NotFound => null,
            ProviderDocumentState.Received or ProviderDocumentState.Sent => DocumentStatus.Sent,
            ProviderDocumentState.Delivered => DocumentStatus.Delivered,
            ProviderDocumentState.Accepted => DocumentStatus.Accepted,
            ProviderDocumentState.Rejected => DocumentStatus.Rejected,
            ProviderDocumentState.Cancelled => DocumentStatus.Cancelled,
            _ => null,
        };

        if (status.State == ProviderDocumentState.Unknown && !string.IsNullOrWhiteSpace(status.Message) && status.Message != invoice.LastError)
        {
            return await RecordStatusNoteAsync(tenantId, invoice, status.Message, ct);
        }

        if (target is null || target == invoice.Status)
        {
            return invoice;
        }

        var path = DocumentLifecycle.FindReconciliationPath(invoice.Status, target.Value);
        if (path.Count == 0)
        {
            Log.NoPath(logger, invoice.Id, invoice.Status, status.State);
            return invoice;
        }

        var critical = invoice.Status == DocumentStatus.Failed && status.State != ProviderDocumentState.NotFound;
        await using (var conn = await connections.OpenForTenantAsync(tenantId, ct))
        {
            await using var scope = await connections.BeginAsync(conn, ct);
            var current = await LoadForUpdateAsync(scope, tenantId, id, ct);
            if (current.Status != invoice.Status)
            {
                await scope.Transaction.RollbackAsync(ct);
                return current;
            }

            current.ProviderReference ??= status.ProviderReference;
            if (target == DocumentStatus.Failed)
            {
                current.LastError = "Sağlayıcıda bulunamadı; bekleme süresi sonunda alınmadığı kabul edildi.";
            }

            if (target is DocumentStatus.Rejected or DocumentStatus.Cancelled)
            {
                current.LastError = status.Message;
            }
            else if (target != DocumentStatus.Failed)
            {
                current.LastError = null;
            }

            foreach (var step in path)
            {
                await TransitionAsync(scope, current, step, actor, status.Message ?? $"Uzlaştırma: sağlayıcı durumu {status.State}", ct);
            }

            await AuditAsync(scope, tenantId, actor, critical ? "RECONCILIATION_CRITICAL_INCIDENT" : "INVOICE_RECONCILED", current,
                new { from = invoice.Status, to = current.Status, providerState = status.State }, ct, critical ? "Failure" : "Success",
                critical ? "Yerelde başarısız görünen belge sağlayıcıda bulundu." : null);
            await scope.Transaction.CommitAsync(ct);
            invoice = current;
        }

        if (critical)
        {
            Log.Critical(logger, invoice.Id, status.State);
        }

        return invoice;
    }

    /// <summary>Durumu değiştirmeden GİB'in son açıklamasını kullanıcıya gösterilecek biçimde kaydeder.</summary>
    private async Task<Invoice> RecordStatusNoteAsync(Guid tenantId, Invoice invoice, string message, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var current = await LoadForUpdateAsync(scope, tenantId, invoice.Id, ct);
        if (current.Status == invoice.Status)
        {
            // UpdatedAt bilerek değişmez: belirsizlik bekleme süresi her sorguda yeniden başlamamalıdır.
            current.LastError = message;
            await invoices.UpdateAsync(current, scope, ct);
            await scope.Transaction.CommitAsync(ct);
        }

        return current;
    }

    public async Task<Invoice> RetryAsync(Guid id, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        var invoice = await RefreshStatusAsync(tenantId, id, actor, ct);
        Require(invoice, DocumentStatus.Failed);

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        Require(invoice, DocumentStatus.Failed);
        await TransitionAsync(scope, invoice, DocumentStatus.Queued, actor, "Yeniden gönderim (aynı ETTN/idempotency anahtarı)", ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_REQUEUED", invoice, null, ct);
        await scope.Transaction.CommitAsync(ct);
        return invoice;
    }

    public async Task<Invoice> BeginExternalIssuanceAsync(Guid id, IssuanceChannel channel, GibPortalEnvironment? environment, Guid externalEttn, string? externalDocumentNumber, string note, object? auditData, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        Require(invoice, DocumentStatus.Approved);
        invoice.IssuanceChannel = channel;
        invoice.PortalEnvironment = environment;
        invoice.PortalSignatureRequested = false;
        invoice.PortalApprovalPending = false;
        invoice.Uuid = externalEttn;
        if (!string.IsNullOrWhiteSpace(externalDocumentNumber))
        {
            invoice.DocumentNumber = externalDocumentNumber.Trim();
        }
        invoice.LastError = null;
        await TransitionAsync(scope, invoice, DocumentStatus.Signing, actor, note, ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_EXTERNAL_DRAFT_CREATED", invoice, auditData, ct);
        await scope.Transaction.CommitAsync(ct);
        return invoice;
    }

    public async Task<Invoice> AbortExternalIssuanceAsync(Guid id, string reason, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        Require(invoice, DocumentStatus.Signing);
        invoice.LastError = reason;
        invoice.IssuanceChannel = IssuanceChannel.Integrator;
        invoice.PortalEnvironment = null;
        invoice.DocumentNumber = null;
        invoice.PortalSignatureRequested = false;
        invoice.PortalApprovalPending = false;
        await TransitionAsync(scope, invoice, DocumentStatus.Approved, actor, reason, ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_EXTERNAL_DRAFT_ABORTED", invoice, new { reason }, ct);
        await scope.Transaction.CommitAsync(ct);
        return invoice;
    }

    public async Task MarkPortalApprovalAsync(Guid id, string? documentNumber, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        Require(invoice, DocumentStatus.Signing);
        if (invoice.PortalApprovalPending)
        {
            return;
        }

        invoice.LastError = "GİB onayı alındı. İmzalı belge doğrulanarak mutabakat tamamlanmalı.";
        invoice.PortalApprovalPending = true;
        invoice.PortalSignatureRequested = false;
        invoice.UpdatedAt = clock.UtcNow;
        await invoices.UpdateAsync(invoice, scope, ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_PORTAL_APPROVAL_PENDING", invoice, new { invoice.Uuid, documentNumber }, ct);
        await scope.Transaction.CommitAsync(ct);
    }

    public async Task SetPortalSignatureRequestedAsync(Guid id, bool requested, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        Require(invoice, DocumentStatus.Signing);
        invoice.PortalSignatureRequested = requested;
        invoice.LastError = requested ? "GİB imza isteğinin sonucu kontrol edilmeli." : null;
        invoice.UpdatedAt = clock.UtcNow;
        await invoices.UpdateAsync(invoice, scope, ct);
        await AuditAsync(scope, tenantId, actor, requested ? "INVOICE_PORTAL_SIGN_REQUESTED" : "INVOICE_PORTAL_SIGN_REJECTED",
            invoice, new { invoice.Uuid }, ct);
        await scope.Transaction.CommitAsync(ct);
    }

    public async Task<Invoice> CompleteExternalIssuanceAsync(Guid id, string documentNumber, string? signedXmlSha256, string? signerSubject, string providerReference, bool evidenceVerified, object? auditData, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        Require(invoice, DocumentStatus.Signing);
        if (invoice.IssuanceChannel == IssuanceChannel.Integrator)
        {
            throw new DomainException("INVOICE_CHANNEL", "Bu fatura harici kanalda düzenlenmiyor.");
        }

        var now = clock.UtcNow;
        invoice.DocumentNumber = documentNumber;
        invoice.SignedXmlSha256 = signedXmlSha256;
        invoice.SignedBy = actor.UserId;
        invoice.SignedAt = now;
        invoice.TransmittedAt = now;
        invoice.ProviderReference = providerReference;
        invoice.PortalEvidenceVerified = evidenceVerified;
        invoice.PortalApprovalPending = false;
        invoice.PortalSignatureRequested = false;
        invoice.LastError = null;
        var note = $"{providerReference}: {documentNumber}";
        await TransitionAsync(scope, invoice, DocumentStatus.Signed, actor, signerSubject ?? note, ct);
        await TransitionAsync(scope, invoice, DocumentStatus.Queued, actor, note, ct);
        await TransitionAsync(scope, invoice, DocumentStatus.Transmitting, actor, note, ct);
        await TransitionAsync(scope, invoice, DocumentStatus.Sent, actor, note, ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_ISSUED_EXTERNALLY", invoice, auditData, ct);
        await scope.Transaction.CommitAsync(ct);
        return invoice;
    }

    public async Task RecordActionAsync(InvoiceAction action, string auditAction, object? auditData, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(action);
        var (tenantId, actor) = Who();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, action.InvoiceId, ct);
        action.TenantId = tenantId;
        action.RequestedBy = actor.UserId;
        action.CreatedAt = clock.UtcNow;
        await invoices.InsertActionAsync(action, scope, ct);
        await AuditAsync(scope, tenantId, actor, auditAction, invoice, auditData, ct);
        await scope.Transaction.CommitAsync(ct);
    }

    /// <summary>İptal ve itiraz süresi: belgenin alıcıya iletilmesinden itibaren 8 gün (GİB e-Fatura kılavuzu v1.2, e-Arşiv kılavuzu v1.1).</summary>
    private const int LegalNoticeDays = 8;

    private static readonly string[] ObjectionMethods = ["NOTER", "TAAHHUTLU_MEKTUP", "TELGRAF", "KEP"];

    /// <summary>Belgenin teslim durumuna ilk geçtiği gün; kayıt yoksa düzenlenme tarihi.</summary>
    private async Task<DateOnly> DeliveredOnAsync(Microsoft.Data.SqlClient.SqlConnection conn, Microsoft.Data.SqlClient.SqlTransaction? transaction, Invoice invoice, CancellationToken ct) =>
        await invoices.GetDeliveredAtAsync(conn, invoice.TenantId, invoice.Id, ct, transaction) is { } at
            ? DateOnly.FromDateTime(TurkeyTime.ToTurkey(at).DateTime)
            : invoice.IssueDate;

    public async Task<Invoice> CancelAsync(Guid id, string reason, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ValidationFailedException("CANCEL_REASON", "İptal gerekçesi zorunludur.", []);
        }

        var invoice = await RefreshStatusAsync(tenantId, id, actor, ct);
        if (invoice.IssuanceChannel == IssuanceChannel.GibPortal)
        {
            throw new ValidationFailedException("CANCEL_VIA_GIB_PORTAL", "Bu fatura GİB e-Arşiv Portal üzerinden düzenlendi; iptal talebi GİB portal ekranından açılmalıdır.", []);
        }

        if (invoice.DocumentType != EDocumentType.EArsiv)
        {
            throw new ValidationFailedException(
                "CANCEL_NOT_SUPPORTED",
                "Doğrudan iptal yalnızca e-Arşiv Fatura için desteklenir. e-Fatura'da 8 gün içinde Ticari Fatura Ret Uygulama Yanıtı veya GİB e-Fatura İptal/İtiraz Portalı (portal.efatura.gov.tr/FaturaIptal/) kullanılmalıdır.",
                []);
        }

        Require(invoice, DocumentStatus.Delivered);
        DateOnly deliveredOn;
        await using (var read = await connections.OpenForTenantAsync(tenantId, ct))
        {
            deliveredOn = await DeliveredOnAsync(read, null, invoice, ct);
        }

        var elapsedDays = clock.TurkeyToday.DayNumber - deliveredOn.DayNumber;
        if (elapsedDays > LegalNoticeDays)
        {
            throw new ValidationFailedException(
                "CANCEL_WINDOW_EXCEEDED",
                $"e-Arşiv fatura iptali alıcıya iletildiği tarihten itibaren en geç {LegalNoticeDays} gün içinde yapılabilir (GİB e-Arşiv İptal Kılavuzu v1.1). Belge {elapsedDays} gün önce iletildiği için iptal yerine iade faturası veya harici itiraz süreci kullanılmalıdır.",
                []);
        }
        if (providers.Active is GibDirectProvider && invoice.GibConnection is not { DocumentType: EDocumentType.EArsiv })
        {
            // Bu belge günlük rapora girmez; iptali GİB'e bildirilmiş gibi gösterilmez.
            throw new ForbiddenOperationException("PROVIDER_OPERATION_UNSUPPORTED",
                "Bu belge GİB doğrudan e-Arşiv bağlantısıyla düzenlenmedi; iptali buradan bildirilemez.");
        }
        var result = await providers.Active.CancelArchiveInvoiceAsync(tenantId, invoice.Uuid, reason, ct);
        var manifest = await vault.StoreAsync(tenantId, invoice.Id, invoice.IssueDate.Year, "cancellation",
            [new EvidenceItem("cancellation.json", "application/json", JsonDefaults.SerializeToUtf8(new { reason, result, by = actor.UserId, at = clock.UtcNow }, indented: true))],
            RetentionClass.VukDocument, ct);

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        // Eşzamanlı iptal veya durum sorgusu belgeyi bu arada kapatmış olabilir: gerekçe yine kaydedilir, ikinci iptal kaydı açılmaz.
        var alreadyCancelled = result.Success && invoice.Status == DocumentStatus.Cancelled;
        if (alreadyCancelled && (await invoices.GetActionsAsync(conn, tenantId, id, ct, scope.Transaction)).Any(a => a is { Kind: InvoiceActionKind.Cancellation, Status: "Completed" }))
        {
            return invoice;
        }

        await invoices.InsertActionAsync(new InvoiceAction
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            InvoiceId = id,
            Kind = InvoiceActionKind.Cancellation,
            Reason = reason,
            Status = result.Success ? "Completed" : "Failed",
            RequestedBy = actor.UserId,
            CreatedAt = clock.UtcNow,
            ProviderReference = result.ProviderReference,
        }, scope, ct);

        if (result.Success && !alreadyCancelled)
        {
            await TransitionAsync(scope, invoice, DocumentStatus.Cancelled, actor, reason, ct);
        }

        await AuditAsync(scope, tenantId, actor, "INVOICE_CANCELLATION", invoice, new { reason, result.Success, result.Message, manifest.ManifestHash }, ct,
            result.Success ? "Success" : "Failure", result.Success ? null : result.Message);
        await scope.Transaction.CommitAsync(ct);

        return result.Success
            ? invoice
            : throw new ValidationFailedException("CANCEL_FAILED", "Sağlayıcı iptali kabul etmedi.", [result.Message ?? string.Empty]);
    }

    public async Task<Invoice> ObjectAsync(Guid id, string method, string? referenceNumber, DateOnly notificationDate, string reason, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        if (!ObjectionMethods.Contains(method, StringComparer.Ordinal))
        {
            throw new ValidationFailedException("OBJECTION_METHOD", "Bildirim yöntemi noter, taahhütlü mektup, telgraf veya KEP olmalıdır (TTK m.18/3).", []);
        }

        if (string.IsNullOrWhiteSpace(referenceNumber))
        {
            throw new ValidationFailedException("OBJECTION_REFERENCE", "İtiraz belgesinin numarası zorunludur (yevmiye, gönderi veya KEP numarası).", []);
        }

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        if (invoice.Status is not (DocumentStatus.Delivered or DocumentStatus.Accepted))
        {
            throw new DomainException("INVOICE_STATE", $"İtiraz yalnızca teslim edilmiş/kabul edilmiş belgeler için kaydedilebilir (mevcut: {invoice.Status}).");
        }

        if (notificationDate > clock.TurkeyToday || notificationDate < invoice.IssueDate)
        {
            throw new ValidationFailedException("OBJECTION_DATE", "Bildirim tarihi faturanın tarihinden önce veya bugünden sonra olamaz.", []);
        }

        // Geç yapılan itiraz da kaydedilir; yalnız sürenin geçtiği işlem geçmişinde görünür.
        var elapsedDays = notificationDate.DayNumber - (await DeliveredOnAsync(conn, scope.Transaction, invoice, ct)).DayNumber;
        var late = elapsedDays > LegalNoticeDays ? $" (teslimden {elapsedDays} gün sonra; {LegalNoticeDays} günlük süre geçmiş)" : string.Empty;

        var action = new InvoiceAction
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            InvoiceId = id,
            Kind = InvoiceActionKind.Objection,
            Method = method,
            ReferenceNumber = referenceNumber,
            NotificationDate = notificationDate,
            Reason = reason,
            Status = "Recorded",
            RequestedBy = actor.UserId,
            CreatedAt = clock.UtcNow,
        };
        var manifest = await vault.StoreAsync(tenantId, id, invoice.IssueDate.Year, "objection",
            [new EvidenceItem("objection.json", "application/json", JsonDefaults.SerializeToUtf8(action, indented: true))], RetentionClass.VukDocument, ct);
        await invoices.InsertActionAsync(action, scope, ct);
        await TransitionAsync(scope, invoice, DocumentStatus.Objected, actor, $"{method} {referenceNumber}{late}", ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_OBJECTION", invoice, new { method, referenceNumber, notificationDate, manifest.ManifestHash }, ct);
        await scope.Transaction.CommitAsync(ct);
        return invoice;
    }

    public async Task<Invoice> GetAsync(Guid id, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        return await invoices.GetAsync(conn, tenantId, id, ct) ?? throw new NotFoundException("Fatura bulunamadı.");
    }

    public async Task<InvoicePage> ListAsync(InvoiceQuery query, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        return await invoices.ListAsync(conn, tenantId, query, ct);
    }

    public async Task<IReadOnlyList<InvoiceOverviewRow>> OverviewAsync(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var today = clock.TurkeyToday;
        var from = new DateOnly(today.Year, today.Month, 1).AddMonths(-5);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        return await invoices.OverviewAsync(conn, tenantId, from, today, ct);
    }

    public async Task<(IReadOnlyList<InvoiceHistoryEntry> History, IReadOnlyList<InvoiceAction> Actions)> GetHistoryAsync(Guid id, CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        _ = await invoices.GetAsync(conn, tenantId, id, ct) ?? throw new NotFoundException("Fatura bulunamadı.");
        return (await invoices.GetHistoryAsync(conn, tenantId, id, ct), await invoices.GetActionsAsync(conn, tenantId, id, ct));
    }

    public async Task<byte[]> GetSignedXmlAsync(Guid id, CancellationToken ct) => await LoadSignedXmlAsync(await GetAsync(id, ct), ct);

    public async Task<byte[]> GetQrPngAsync(Guid id, CancellationToken ct)
    {
        var invoice = await GetAsync(id, ct);
        var manifest = (await vault.ListAsync(invoice.TenantId, invoice.Id, ct)).LastOrDefault(m => m.Stage == SignedStage)
            ?? throw new NotFoundException("Fatura henüz imzalanmamış; karekod yok.");
        return await vault.ReadAsync(invoice.TenantId, invoice.Id, manifest.Sequence, "qr.png", ct) ?? throw new NotFoundException("Karekod bulunamadı.");
    }

    public async Task<IReadOnlyList<Models.Evidence.EvidenceManifest>> GetEvidenceAsync(Guid id, CancellationToken ct)
    {
        var invoice = await GetAsync(id, ct);
        return await vault.ListAsync(invoice.TenantId, invoice.Id, ct);
    }

    public async Task<EvidenceVerification> VerifyEvidenceAsync(Guid id, CancellationToken ct)
    {
        var invoice = await GetAsync(id, ct);
        var verification = await vault.VerifyAsync(invoice.TenantId, invoice.Id, ct);
        if (invoice.SignedXmlSha256 is { } expected)
        {
            var signed = await LoadSignedXmlAsync(invoice, ct, verifyHash: false);
            if (Hashing.Sha256Hex(signed) != expected)
            {
                verification = verification with
                {
                    IsValid = false,
                    Problems = [.. verification.Problems, "İmzalı XML hash'i veritabanındaki kayıtla uyuşmuyor."],
                };
            }
        }

        return verification;
    }

    private async Task<Models.Catalog.Customer> SaveCustomerCardAsync(
        Guid tenantId, Actor actor, InvoiceParty party, Models.Catalog.Customer? existing, bool? isEFaturaRegistered, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var card = new Models.Catalog.Customer
        {
            Id = existing?.Id ?? Guid.CreateVersion7(now),
            TenantId = tenantId,
            TaxId = party.TaxId,
            Title = party.Title,
            FirstName = party.FirstName,
            FamilyName = party.FamilyName,
            Regime = party.Regime,
            TaxOffice = party.TaxOffice,
            ProvinceName = party.City,
            DistrictName = party.District,
            NeighborhoodName = party.Neighborhood,
            Street = party.Street,
            BuildingNumber = party.BuildingNumber,
            PostalCode = party.PostalCode,
            Country = string.IsNullOrWhiteSpace(party.Country) ? "Türkiye" : party.Country,
            Email = party.Email,
            Phone = party.Phone,
            IsEFaturaRegistered = isEFaturaRegistered ?? existing?.IsEFaturaRegistered ?? false,
            EFaturaAlias = party.Alias,
            Notes = existing?.Notes,
            IsActive = true,
            CreatedBy = existing?.CreatedBy ?? actor.UserId,
            CreatedAt = existing?.CreatedAt ?? now,
            UpdatedAt = now,
        };
        await customers.UpsertAsync(card, ct);
        return card;
    }

    private (Guid TenantId, Actor Actor) Who() =>
        (context.RequireTenant(), new Actor(context.RequireUser(), context.IsSystem));

    private async Task ResolveCustomerAsync(Invoice invoice, Actor actor, CustomerCardOptions? options, CancellationToken ct)
    {
        var buyer = invoice.Customer;
        buyer.TaxId = buyer.TaxId.Trim();
        var card = await customers.GetByTaxIdAsync(invoice.TenantId, buyer.TaxId, ct);
        // When a verified GİB PK list (pk.xml or live GİB portal sync) is active, it is authoritative.
        // Only in local Sandbox mode (without a PK feed) may an explicit request flag or active customer card determine status.
        var sandboxFlag = options?.IsEFaturaRegistered ?? (card is { IsActive: true } && card.IsEFaturaRegistered);
        var entry = directory.Resolve(buyer.TaxId, sandboxFlag);

        // Prevent silent downgrade: if caller explicitly requested e-Fatura but verified GİB PK list proves buyer is NOT registered, reject clearly.
        if (entry.Source is not "Sandbox" && options?.IsEFaturaRegistered == true && !entry.Registered)
        {
            throw new ValidationFailedException(
                "EFATURA_BUYER_NOT_REGISTERED",
                $"Alıcı ({buyer.TaxId}) GİB e-Fatura posta kutusu listesinde kayıtlı görünmüyor; e-Fatura olarak düzenlenemez.",
                []);
        }

        buyer.IsEFaturaRegistered = entry.Registered;
        buyer.Alias = entry.Choose(buyer.Alias ?? (card is { IsActive: true } ? card.EFaturaAlias : null));
        if (options is { Save: true } && buyer.TaxId != TaxIdentifier.AnonymousConsumer)
            await SaveCustomerCardAsync(invoice.TenantId, actor, buyer, card, entry.Registered, ct);
    }

    /// <summary>e-Arşiv belgesi, günlük rapora yazılamayacak durumdaysa numara ayrılmadan reddedilir.</summary>
    private async Task EnsureEArchiveReadyAsync(Invoice invoice, Microsoft.Data.SqlClient.SqlConnection conn, Microsoft.Data.SqlClient.SqlTransaction transaction, CancellationToken ct)
    {
        if (invoice.DocumentType != EDocumentType.EArsiv)
        {
            return;
        }

        if (invoice.InternetSale?.Problems() is { Count: > 0 } problems)
        {
            throw new ValidationFailedException("EARSIV_INTERNET_SALE_INCOMPLETE", "İnternet satış bilgileri eksik; belge imzalanmadı.", problems);
        }

        if (providers.Active is not GibDirectProvider)
        {
            return;
        }

        if (invoice.InternetSale is null && invoice.OrderId is { } orderId)
        {
            await using var cmd = conn.Command("SELECT Channel FROM dbo.Orders WHERE TenantId = @t AND Id = @id AND IntegrationId IS NOT NULL", transaction);
            if (await cmd.With("@t", invoice.TenantId).With("@id", orderId).ExecuteScalarAsync(ct) is string channel)
            {
                throw new ValidationFailedException("EARSIV_INTERNET_SALE_INCOMPLETE",
                    $"Bu belge {channel} siparişinden oluşturuldu; internet satış bilgilerini girin. Belge imzalanmadı.", []);
            }
        }

        _ = await gibConnections.ResolveAsync(invoice.TenantId, invoice.Supplier.TaxId, EDocumentType.EArsiv, ct)
            ?? throw new ValidationFailedException("EARSIV_CONNECTION_REQUIRED",
                "Etkin ve varsayılan bir 'GİB Doğrudan e-Arşiv' bağlantı profili yok; belge GİB'e bildirilemeyeceği için imzalanmadı.", []);
        reportLinks.EnsurePublic();
    }

    internal async Task EnsureCurrentRouteAsync(Invoice invoice, CancellationToken ct)
    {
        var buyer = invoice.Customer;
        var entry = directory.Resolve(buyer.TaxId, buyer.IsEFaturaRegistered);
        var current = await tenants.GetAsync(invoice.TenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");
        var expected = entry.Registered ? EDocumentType.EFatura : EDocumentType.EArsiv;
        if (!current.IsActive || current.Profile.TaxId != invoice.Supplier.TaxId ||
            (entry.Registered ? !current.Profile.IsEFaturaRegistered : !current.Profile.IsEArchiveRegistered) ||
            invoice.DocumentType != expected || entry.Registered != buyer.IsEFaturaRegistered ||
            entry.Choose(buyer.Alias) != buyer.Alias ||
            (expected == EDocumentType.EFatura && invoice.Profile == InvoiceProfile.EARSIVFATURA) ||
            (expected == EDocumentType.EArsiv && invoice.Profile != InvoiceProfile.EARSIVFATURA))
            throw new ConflictException("INVOICE_ROUTE_CHANGED", "Firma, kayıt durumu, belge profili veya posta kutusu değişti. Taslağı güncelleyip tekrar onaylayın.");
    }

    private void ApplyDecision(Invoice invoice, ComplianceDecision decision)
    {
        invoice.Decision = decision;
        invoice.DocumentType = decision.DocumentType;
        invoice.Profile = decision.DocumentType switch
        {
            EDocumentType.EArsiv => InvoiceProfile.EARSIVFATURA,
            EDocumentType.EFatura when invoice.Profile == InvoiceProfile.EARSIVFATURA => InvoiceProfile.TEMELFATURA,
            _ => invoice.Profile,
        };
    }

    private async Task<Invoice> LoadForUpdateAsync(DbScope scope, Guid tenantId, Guid id, CancellationToken ct) =>
        await invoices.GetAsync(scope.Connection, tenantId, id, ct, scope.Transaction) ?? throw new NotFoundException("Fatura bulunamadı.");

    private static void Require(Invoice invoice, DocumentStatus expected)
    {
        if (invoice.Status != expected)
        {
            throw new DomainException("INVOICE_STATE", $"Bu işlem için fatura {expected} durumunda olmalıdır (mevcut: {invoice.Status}).");
        }
    }

    private async Task TransitionAsync(DbScope scope, Invoice invoice, DocumentStatus to, Actor actor, string? note, CancellationToken ct)
    {
        var from = invoice.Status;
        invoice.TransitionTo(to);
        invoice.UpdatedAt = clock.UtcNow;
        await invoices.UpdateAsync(invoice, scope, ct);
        await invoices.AddHistoryAsync(scope, invoice, from, actor.UserId, note, ct);
        if (InvoiceEvents.ForTransition(from, to) is { } eventType)
        {
            await PublishAsync(scope, invoice, eventType, from, actor, note, ct);
        }
    }

    private Task PublishAsync(DbScope scope, Invoice invoice, string eventType, DocumentStatus? from, Actor actor, string? note, CancellationToken ct) =>
        events.EnqueueAsync(
            scope,
            invoice.TenantId,
            eventType,
            "Invoice",
            invoice.Id.ToString(),
            JsonDefaults.Serialize(new InvoiceEventPayload(invoice.Id, from?.ToString(), invoice.Status.ToString(), actor.UserId, note)),
            clock.UtcNow,
            ct);

    public async Task<Invoice?> FindAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        return await invoices.GetAsync(conn, tenantId, id, ct);
    }

    public async Task<Invoice?> FindByIdSystemAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await connections.OpenSystemAsync(ct);
        return await invoices.GetByIdSystemAsync(conn, id, ct);
    }

    public async Task<(byte[] Bytes, bool IsSigned)> GetBestXmlAsync(Invoice invoice, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (await TryGetSignedXmlAsync(invoice, ct) is { Length: > 0 } signed)
        {
            return (signed, true);
        }

        return (ToBytes(ublWriter.WritePreview(invoice)), false);
    }

    public async Task<byte[]?> TryGetSignedXmlAsync(Invoice invoice, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        try
        {
            return await LoadSignedXmlAsync(invoice, ct);
        }
        catch (NotFoundException)
        {
            return null;
        }
    }

    public async Task<byte[]?> TryGetQrPngAsync(Invoice invoice, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var manifest = (await vault.ListAsync(invoice.TenantId, invoice.Id, ct)).LastOrDefault(m => m.Stage == SignedStage);
        return manifest is null ? null : await vault.ReadAsync(invoice.TenantId, invoice.Id, manifest.Sequence, "qr.png", ct);
    }

    private Task<AuditEvent> AuditAsync(
        DbScope scope,
        Guid tenantId,
        Actor actor,
        string action,
        Invoice invoice,
        object? data,
        CancellationToken ct,
        string result = "Success",
        string? failure = null)
    {
        var entry = new AuditEntry(action, "Invoice", invoice.Id.ToString(), result, data, failure);
        return actor.IsSystem ? audit.AppendSystemAsync(tenantId, entry, scope, ct) : audit.AppendAsync(entry, scope, ct);
    }

    private async Task<byte[]> LoadSignedXmlAsync(Invoice invoice, CancellationToken ct, bool verifyHash = true)
    {
        var manifest = (await vault.ListAsync(invoice.TenantId, invoice.Id, ct)).LastOrDefault(m => m.Stage == SignedStage)
            ?? throw new NotFoundException("Fatura henüz imzalanmamış.");
        var bytes = await vault.ReadAsync(invoice.TenantId, invoice.Id, manifest.Sequence, "signed.xml", ct)
            ?? throw new NotFoundException("İmzalı XML kanıt kasasında bulunamadı.");
        if (verifyHash && invoice.SignedXmlSha256 is { } expected && Hashing.Sha256Hex(bytes) != expected)
        {
            throw new InvalidOperationException("Kanıt kasasındaki imzalı XML veritabanındaki hash ile uyuşmuyor (bütünlük ihlali).");
        }

        return bytes;
    }

    internal static byte[] ToBytes(XmlDocument document)
    {
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false }))
        {
            document.Save(writer);
        }

        return stream.ToArray();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Fatura {InvoiceId} gönderim sonucu belirsiz (InDoubt): {Message}. Uzlaştırma bekleniyor.")]
        public static partial void InDoubt(ILogger logger, Guid invoiceId, string? message);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Fatura {InvoiceId}: {Status} durumundan sağlayıcı durumu {ProviderState} için güvenli uzlaştırma yolu yok.")]
        public static partial void NoPath(ILogger logger, Guid invoiceId, DocumentStatus status, ProviderDocumentState providerState);

        [LoggerMessage(Level = LogLevel.Critical, Message = "KRİTİK: Fatura {InvoiceId} yerelde Failed iken sağlayıcıda {ProviderState} durumunda bulundu. Mükerrer gönderim riski — inceleme gerekli.")]
        public static partial void Critical(ILogger logger, Guid invoiceId, ProviderDocumentState providerState);
    }
}
