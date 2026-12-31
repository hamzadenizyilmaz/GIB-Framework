using System.ComponentModel.DataAnnotations;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using GIBFramework.DAL;
using GIBFramework.DAL.Invoices;
using GIBFramework.DAL.Messaging;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.Tenancy;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Integrations;
using GIBFramework.Services.Invoices;
using GIBFramework.Services.Messaging;

namespace GIBFramework.Services.Integrations;

public sealed record IntegrationView(
    Guid Id,
    IntegrationKind Kind,
    string Name,
    bool IsActive,
    Dictionary<string, string?> Settings,
    IReadOnlyList<string> Events,
    Dictionary<string, bool> Secrets,
    string InboundUrl,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastInboundAt,
    DateTimeOffset? LastOutboundAt,
    IntegrationSetup? Setup = null);

public sealed record SaveIntegrationRequest(
    IntegrationKind Kind,
    [Required, StringLength(100, MinimumLength = 2)] string Name,
    bool IsActive,
    Dictionary<string, string?>? Settings,
    Dictionary<string, string?>? Secrets,
    List<string>? Events);

public sealed record IntegrationSetup(string InboundUrl, string SignatureHeader, bool HasSigningSecret, string? SigningSecret, string? FileName, string? Code, IReadOnlyList<string> Steps);

public sealed record InboundResult(int StatusCode, object Body);

public sealed partial class IntegrationService(
    IntegrationRepository repository,
    SqlConnectionFactory connections,
    InvoiceService invoices,
    IInvoiceRepository legacyInvoices,
    InvoiceDocumentService documents,
    ITenantRepository tenants,
    RequestTenantContext requestContext,
    ITenantContext context,
    IDataProtectionProvider dataProtection,
    IHttpClientFactory httpFactory,
    IHostEnvironment environment,
    Infrastructure.OutboundNetwork network,
    IEnumerable<IMarketplaceClient> marketplaces,
    IAuditTrail audit,
    Services.Signing.SigningPolicyService signingPolicies,
    AppOptions app,
    IClock clock,
    ILogger<IntegrationService> logger)
{
    public const string HttpClientName = "Integrations";
    public const string SignatureHeader = "X-GibFramework-Signature";
    public const string AnonymousConsumer = TaxIdentifier.AnonymousConsumer;

    private const string ConfigErrorPrefix = "Yapılandırma: ";

    private static readonly TimeSpan[] Backoff =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6), TimeSpan.FromHours(12),
    ];

    private readonly IDataProtector _protector = dataProtection.CreateProtector("GIBFramework.Integrations.v1");
    private readonly IDataProtector _deliveryProtector = dataProtection.CreateProtector("GIBFramework.IntegrationPayload.v1");

    public string InboundUrl(Guid id) => $"{app.BaseUrl}/v3/api/hooks/{id}";

    public async Task<IReadOnlyList<IntegrationView>> ListAsync(CancellationToken ct) =>
        [.. (await repository.ListAsync(context.RequireTenant(), ct)).Select(i => View(i))];

    public async Task<IntegrationView> GetAsync(Guid id, CancellationToken ct) => View(await LoadOwnedAsync(id, ct));

    public async Task<IntegrationView> CreateAsync(SaveIntegrationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.UtcNow;
        var integration = new Integration
        {
            Id = Guid.CreateVersion7(now),
            TenantId = context.RequireTenant(),
            Kind = request.Kind,
            CreatedBy = context.RequireUser(),
            CreatedAt = now,
            UpdatedAt = now,
        };
        Apply(integration, request, []);
        await repository.InsertAsync(integration, ct);
        await AuditAsync(integration, "INTEGRATION_CREATED", ct);
        return ViewAfterSave(integration, request, null);
    }

    public async Task<IntegrationView> UpdateAsync(Guid id, SaveIntegrationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var integration = await LoadOwnedAsync(id, ct);
        if (request.Kind != integration.Kind)
        {
            throw new ValidationFailedException("INTEGRATION_KIND", "Entegrasyon türü değiştirilemez.", []);
        }

        var existing = Secrets(integration);
        Apply(integration, request, existing);
        integration.UpdatedAt = clock.UtcNow;
        await repository.UpdateAsync(integration, ct);
        await AuditAsync(integration, "INTEGRATION_UPDATED", ct);
        return ViewAfterSave(integration, request, existing.GetValueOrDefault(IntegrationCatalog.SigningSecret));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var integration = await LoadOwnedAsync(id, ct);
        await repository.DeleteAsync(integration.TenantId, id, ct);
        await AuditAsync(integration, "INTEGRATION_DELETED", ct);
    }

    public async Task<IntegrationView> RotateSecretAsync(Guid id, CancellationToken ct)
    {
        var integration = await LoadOwnedAsync(id, ct);
        var secrets = Secrets(integration);
        secrets[IntegrationCatalog.SigningSecret] = NewSecret();
        integration.SecretsProtected = _protector.Protect(JsonDefaults.Serialize(secrets));
        integration.UpdatedAt = clock.UtcNow;
        await repository.UpdateAsync(integration, ct);
        await AuditAsync(integration, "INTEGRATION_SECRET_ROTATED", ct);
        return View(integration, Setup(integration, reveal: true));
    }

    public async Task<IntegrationSetup> SetupAsync(Guid id, CancellationToken ct) => Setup(await LoadOwnedAsync(id, ct), reveal: false);

    private IntegrationView ViewAfterSave(Integration integration, SaveIntegrationRequest request, string? previousSecret)
    {
        var generated = string.IsNullOrWhiteSpace(request.Secrets?.GetValueOrDefault(IntegrationCatalog.SigningSecret))
            && Secrets(integration).GetValueOrDefault(IntegrationCatalog.SigningSecret) is { } current && current != previousSecret;
        return View(integration, generated ? Setup(integration, reveal: true) : null);
    }

    private IntegrationSetup Setup(Integration integration, bool reveal)
    {
        var info = IntegrationCatalog.Get(integration.Kind);
        var stored = Secrets(integration).GetValueOrDefault(IntegrationCatalog.SigningSecret);
        var secret = reveal ? stored : null;
        var codeSecret = secret ?? "IMZA_ANAHTARINIZ";
        var url = InboundUrl(integration.Id);
        var (file, code) = integration.Kind switch
        {
            IntegrationKind.Whmcs => ("gibframework.php", HookCode.Whmcs(url, codeSecret, integration.Setting("taxIdField") ?? "TC Kimlik / Vergi No")),
            IntegrationKind.WiseCp => ("hooks.php", HookCode.WiseCp(url, codeSecret)),
            IntegrationKind.Webhook => ("ornek-istek.sh", HookCode.Curl(url, codeSecret)),
            _ => ((string?)null, (string?)null),
        };
        return new IntegrationSetup(url, info.Inbound ? info.SignatureHeader : SignatureHeader, !string.IsNullOrEmpty(stored), secret, file, code, info.Steps);
    }

    public async Task<IReadOnlyList<IntegrationDelivery>> DeliveriesAsync(Guid id, CancellationToken ct)
    {
        var integration = await LoadOwnedAsync(id, ct);
        return (await repository.DeliveriesAsync(integration.TenantId, id, 100, ct)).Select(SafeDelivery).ToArray();
    }

    public async Task<bool> RetryAsync(Guid id, Guid deliveryId, CancellationToken ct)
    {
        var integration = await LoadOwnedAsync(id, ct);
        if (await repository.RetryDeliveryAsync(integration.TenantId, integration.Id, deliveryId, clock.UtcNow, ct))
            return true;
        if (!integration.IsActive || !IsMarketplace(integration.Kind)) return false;
        await using var lease = await connections.AcquireTenantLockAsync(integration.TenantId, $"integration-sync:{integration.Id:N}", ct);
        var current = await repository.GetAsync(integration.Id, integration.TenantId, ct);
        if (current is not { IsActive: true }) return false;
        var pending = await repository.PendingImportsAsync(current.TenantId, current.Id, null, deliveryId, ct);
        if (pending.Count == 0) return false;
        await RunImportAsync(current, pending[0], ct);
        return true;
    }

    public async Task<IntegrationDelivery> TestAsync(Guid id, CancellationToken ct)
    {
        var integration = await LoadOwnedAsync(id, ct);
        if (integration.Setting(IntegrationCatalog.WebhookUrl) is null)
        {
            throw new ValidationFailedException("INTEGRATION_NO_WEBHOOK", "Deneme için önce bildirim adresi (webhook URL) girin.", []);
        }

        var now = clock.UtcNow;
        var delivery = new IntegrationDelivery
        {
            Id = Guid.CreateVersion7(now),
            TenantId = integration.TenantId,
            IntegrationId = integration.Id,
            Direction = DeliveryDirection.Out,
            EventType = "ping",
            Status = DeliveryStatus.Pending,
            RequestBody = ProtectPayload(integration, JsonDefaults.Serialize(new { id = Guid.NewGuid(), @event = "ping", createdAt = now, tenantId = integration.TenantId, data = new { message = "GIB Framework bağlantı denemesi" } })),
            CreatedAt = now,
            NextAttemptAt = now.AddMinutes(5),
            LeaseId = Guid.NewGuid(),
            Attempts = 1,
        };
        await repository.InsertDeliveryAsync(delivery, ct);
        await DeliverAsync(delivery, ct);
        return SafeDelivery((await repository.DeliveriesAsync(integration.TenantId, integration.Id, 20, ct)).First(d => d.Id == delivery.Id));
    }

    private static IntegrationDelivery SafeDelivery(IntegrationDelivery delivery)
    {
        delivery.RequestBody = null;
        delivery.ResponseBody = null;
        if (delivery.Error is not null && delivery.EventType is not ("marketplace.import" or "marketplace.micro-export")
            && !delivery.Error.StartsWith(ConfigErrorPrefix, StringComparison.Ordinal))
            delivery.Error = delivery.HttpStatus is { } status ? $"HTTP {status}. Teslimat durumunu kontrol edin." : "Teslimat durumunu kontrol edin.";
        return delivery;
    }

    public async Task<InboundResult> ReceiveAsync(Guid id, Stream input, long? contentLength, IHeaderDictionary headers, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(headers);
        const int pingLimit = 64;
        var signed = !string.IsNullOrWhiteSpace(headers[SignatureHeader])
            || !string.IsNullOrWhiteSpace(headers["X-WC-Webhook-Signature"])
            || !string.IsNullOrWhiteSpace(headers["X-Shopify-Hmac-Sha256"]);
        if (!signed && contentLength > pingLimit)
            return new InboundResult(StatusCodes.Status401Unauthorized, new { error = "İmza doğrulanamadı." });

        var integration = await repository.GetAsync(id, null, ct);
        if (integration is null || !integration.IsActive || !IntegrationCatalog.Get(integration.Kind).Inbound)
        {
            return new InboundResult(StatusCodes.Status404NotFound, new { error = "Entegrasyon bulunamadı veya kapalı." });
        }

        var now = clock.UtcNow;
        var log = new IntegrationDelivery
        {
            Id = Guid.CreateVersion7(now),
            TenantId = integration.TenantId,
            IntegrationId = integration.Id,
            Direction = DeliveryDirection.In,
            EventType = "webhook",
            Attempts = 1,
            CreatedAt = now,
            CompletedAt = now,
        };

        async Task<InboundResult> Finish(DeliveryStatus status, int code, object response, string? error = null)
        {
            log.Status = status;
            log.HttpStatus = code;
            log.Error = error is null ? null : $"Gelen istek işlenemedi (HTTP {code}).";
            await repository.InsertDeliveryAsync(log, CancellationToken.None);
            if (status == DeliveryStatus.Succeeded)
            {
                await repository.TouchAsync(integration.TenantId, integration.Id, DeliveryDirection.In, now, CancellationToken.None);
            }
            return new InboundResult(code, response);
        }

        var isPluginSigned = integration.Kind == IntegrationKind.WooCommerce && headers.ContainsKey(SignatureHeader);
        var signatureKind = isPluginSigned ? IntegrationKind.Webhook : integration.Kind;
        var signature = headers[SignatureName(signatureKind)];
        if (signature.Count != 1 || !HasSignatureFormat(signatureKind, signature[0]?.Trim()))
        {

            if (integration.Kind == IntegrationKind.WooCommerce && !signed && !(contentLength > pingLimit))
            {
                var ping = new byte[pingLimit + 1];
                var length = await input.ReadAtLeastAsync(ping, ping.Length, false, ct);
                const string prefix = "webhook_id=";
                if (length <= pingLimit && Encoding.UTF8.GetString(ping, 0, length) is var value
                    && value.StartsWith(prefix, StringComparison.Ordinal)
                    && long.TryParse(value.AsSpan(prefix.Length), System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var webhookId) && webhookId > 0)
                {
                    log.EventType = "ping";
                    return await Finish(DeliveryStatus.Ignored, 200, new { ok = true, message = "WooCommerce ping alındı." });
                }
            }
            return new InboundResult(StatusCodes.Status401Unauthorized, new { error = "İmza doğrulanamadı." });
        }

        var secret = Secrets(integration).GetValueOrDefault(IntegrationCatalog.SigningSecret);
        if (string.IsNullOrEmpty(secret))
            return new InboundResult(StatusCodes.Status401Unauthorized, new { error = "İmza doğrulanamadı." });
        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, ct);
        var body = buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length));
        if (!VerifySignature(signatureKind, secret, body.Span, headers))
            return new InboundResult(StatusCodes.Status401Unauthorized, new { error = "İmza doğrulanamadı." });
        if (integration.Kind == IntegrationKind.Shopify && integration.Setting("shopDomain") is { } shop
            && !string.Equals(shop, headers["X-Shopify-Shop-Domain"].ToString(), StringComparison.OrdinalIgnoreCase))
            return await Finish(DeliveryStatus.Failed, 403, new { error = "Shopify mağazası entegrasyonla eşleşmiyor." }, "Mağaza eşleşmedi.");

        log.EventType = OutboxEventRepository.Truncate(headers["X-WC-Webhook-Topic"].FirstOrDefault() ?? headers["X-Shopify-Topic"].FirstOrDefault() ?? "order", 100);
        MapResult mapped;
        try
        {
            using var doc = JsonDocument.Parse(body);
            mapped = InboundMappers.Map(integration, doc.RootElement, headers["X-Shopify-Topic"].FirstOrDefault(), preferGeneric: isPluginSigned);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            return await Finish(DeliveryStatus.Failed, 400, new { error = "Gövde okunamadı: " + ex.Message }, ex.Message);
        }

        if (mapped.Order is not { } order)
        {
            return await Finish(DeliveryStatus.Ignored, 200, new { ok = true, ignored = mapped.IgnoredReason });
        }

        log.ExternalId = ExternalKey(order.ExternalId);
        var import = await ImportAsync(integration, order, ct);
        log.InvoiceId = import.InvoiceId;
        return await Finish(import.Status, import.HttpStatus, import.Response, import.Error);
    }

    public static readonly IntegrationKind[] MarketplaceKinds = [IntegrationKind.Trendyol, IntegrationKind.Hepsiburada, IntegrationKind.N11];

    public static bool IsMarketplace(IntegrationKind kind) => MarketplaceKinds.Contains(kind);

    public async Task<object> SyncAsync(Guid id, CancellationToken ct) => await SyncCoreAsync(await LoadOwnedAsync(id, ct), ct);

    public async Task<int> SyncDueAsync(CancellationToken ct)
    {
        var count = 0;
        var now = clock.UtcNow;
        foreach (var integration in await repository.ActiveByKindsAsync(MarketplaceKinds, ct))
        {
            if (await repository.InboundCooldownAsync(integration.TenantId, integration.Id, now, ct) is not null)
                continue;
            var minutes = int.TryParse(integration.Setting("pollMinutes"), out var m) ? Math.Clamp(m, 5, 1440) : 15;
            if (integration.LastInboundAt is { } last && last.AddMinutes(minutes) > now)
            {
                continue;
            }

            try
            {
                await SyncCoreAsync(integration, ct);
                count++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Log.SyncFailed(logger, integration.Id, ex.Message);
            }
        }

        return count;
    }

    private async Task<object> SyncCoreAsync(Integration integration, CancellationToken ct)
    {
        if (!IsMarketplace(integration.Kind))
        {
            throw new ValidationFailedException("INTEGRATION_NOT_MARKETPLACE", "Bu entegrasyon sipariş çekmez; siparişler gelen adrese gönderilir.", []);
        }

        await using var syncLock = await connections.AcquireTenantLockAsync(integration.TenantId, $"integration-sync:{integration.Id:N}", ct);
        var current = await repository.GetAsync(integration.Id, integration.TenantId, ct);
        return current is { IsActive: true } ? await SyncLockedAsync(current, ct)
            : throw new NotFoundException("Etkin entegrasyon bulunamadı.");
    }

    private async Task<object> SyncLockedAsync(Integration integration, CancellationToken ct)
    {

        var client = marketplaces.First(c => c.Kind == integration.Kind);
        var now = clock.UtcNow;
        foreach (var pending in await repository.PendingImportsAsync(integration.TenantId, integration.Id, now, null, ct))
            await RunImportAsync(integration, pending, ct);
        var maxDays = integration.Kind == IntegrationKind.Trendyol ? 13 : 14;
        var initialDays = int.TryParse(integration.Setting("initialDays"), out var d) ? Math.Clamp(d, 1, maxDays) : 3;
        var from = integration.SyncCheckpointAt?.AddHours(-3) ?? now.AddDays(-initialDays);
        if (from < now.AddDays(-maxDays))
        {
            from = now.AddDays(-maxDays);
        }

        var to = now;
        int created = 0, skipped = 0, failed = 0;
        string? error = null;
        if (await repository.InboundCooldownAsync(integration.TenantId, integration.Id, now, ct) is { } nextAttemptAt)
            return new { created, skipped, failed, error = "Pazaryeri bekleme süresi devam ediyor.", from, to, nextAttemptAt };
        try
        {
            var orders = await client.FetchAsync(integration, Secrets(integration), from, to, ct);
            foreach (var mo in orders)
            {
                var externalId = ExternalKey(mo.Order.ExternalId);
                if (await repository.OrderExistsAsync(integration.TenantId, integration.Id, externalId, ct)
                    || await repository.ImportQueuedAsync(integration.TenantId, integration.Id, externalId, ct))
                {
                    skipped++;
                    continue;
                }

                const string microExport = "Mikro ihracat profili incelemesi gerekiyor; otomatik fatura oluşturulmadı.";
                var at = clock.UtcNow;
                var delivery = new IntegrationDelivery
                {
                    Id = Guid.CreateVersion7(at),
                    TenantId = integration.TenantId,
                    IntegrationId = integration.Id,
                    Direction = DeliveryDirection.In,
                    EventType = mo.IsMicroExport ? "marketplace.micro-export" : "marketplace.import",
                    Status = mo.IsMicroExport ? DeliveryStatus.Failed : DeliveryStatus.Pending,
                    HttpStatus = mo.IsMicroExport ? 422 : null,
                    NextAttemptAt = mo.IsMicroExport ? null : at,
                    RequestBody = mo.IsMicroExport ? null : ProtectPayload(integration, JsonDefaults.Serialize(mo.Order)),
                    Error = mo.IsMicroExport ? microExport : null,
                    ExternalId = externalId,
                    CreatedAt = at,
                    CompletedAt = mo.IsMicroExport ? at : null,
                };
                await repository.InsertDeliveryAsync(delivery, ct);
                if (!mo.IsMicroExport && await RunImportAsync(integration, delivery, ct))
                {
                    created++;
                }
                else
                {
                    failed++;
                }
            }
            await repository.AdvanceCheckpointAsync(integration.TenantId, integration.Id, to, ct);
        }
        catch (MarketplaceException ex)
        {
            error = ex.Message;
            await repository.InsertDeliveryAsync(new IntegrationDelivery
            {
                Id = Guid.CreateVersion7(now),
                TenantId = integration.TenantId,
                IntegrationId = integration.Id,
                Direction = DeliveryDirection.In,
                EventType = $"{integration.Kind.ToString().ToLowerInvariant()}.sync",
                Status = DeliveryStatus.Failed,
                Attempts = 1,
                HttpStatus = ex.HttpStatus,
                NextAttemptAt = ex.HttpStatus == 429 ? clock.UtcNow.Add(ex.RetryAfter is { } delay && delay > TimeSpan.Zero ? delay : TimeSpan.FromMinutes(5)) : null,
                Error = ex.Message,
                CreatedAt = now,
                CompletedAt = clock.UtcNow,
            }, ct);
        }

        return new { created, skipped, failed, error, from, to };
    }

    private sealed record ImportResult(DeliveryStatus Status, int HttpStatus, object Response, string? Error, Guid? InvoiceId);

    private async Task<bool> RunImportAsync(Integration integration, IntegrationDelivery delivery, CancellationToken ct)
    {
        ImportResult result;
        try
        {
            var order = JsonDefaults.Deserialize<InboundOrder>(UnprotectPayload(integration, delivery.RequestBody) ?? string.Empty);
            result = await ImportAsync(integration, order, ct);
        }
        catch (Exception ex) when (ex is JsonException or CryptographicException or InvalidDataException)
        {
            await repository.FinishImportAsync(delivery, DeliveryStatus.Failed, 422, null, "Korunan sipariş verisi okunamadı.", null, clock.UtcNow, ct);
            return false;
        }

        var success = result.Status == DeliveryStatus.Succeeded;
        var now = clock.UtcNow;
        var retry = !success && delivery.Attempts < Backoff.Length ? now.Add(Backoff[delivery.Attempts]) : (DateTimeOffset?)null;
        await repository.FinishImportAsync(delivery, retry.HasValue ? DeliveryStatus.Pending : result.Status,
            result.HttpStatus, result.InvoiceId, success ? null : "Sipariş faturaya aktarılamadı. Sipariş ve firma ayarlarını kontrol edin.", retry, now, ct);
        return success;
    }

    private static string ExternalKey(string externalId) =>
        externalId.Length <= 100 && !externalId.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? externalId : "sha256:" + Hashing.Sha256Hex(externalId);

    private async Task<ImportResult> ImportAsync(Integration integration, InboundOrder order, CancellationToken ct)
    {
        if (order.Lines.Count == 0)
        {
            return new ImportResult(DeliveryStatus.Failed, 422, new { error = "Siparişte satır yok." }, "Siparişte satır yok.", null);
        }

        var rawKey = $"int:{integration.Id:N}:{order.ExternalId}";
        var key = rawKey.Length <= 100 ? rawKey : $"integration-sha256:{Hashing.Sha256Hex(rawKey)}";
        var externalId = ExternalKey(order.ExternalId);
        var prior = (context.TenantId, context.UserId, context.Ip, context.UserAgent, context.CorrelationId, context.Roles, context.IsSystem);
        requestContext.SetUser(integration.TenantId, $"entegrasyon:{integration.Name}", prior.Ip, $"GIBFramework-{integration.Kind}", prior.CorrelationId, [Roles.ApiClient]);
        try
        {
            if (rawKey.Length > 100)
            {
                await using var connection = await connections.OpenForTenantAsync(integration.TenantId, ct);
                var legacy = await legacyInvoices.GetByIdempotencyKeyAsync(connection, integration.TenantId, rawKey[..100], ct);
                if (legacy is not null)
                {

                    if (order.OrderNumber is not { Length: > 0 and <= 50 } number || string.IsNullOrEmpty(legacy.OrderNumber))
                        throw new ConflictException("INTEGRATION_LEGACY_ORDER", "Eski sipariş eşleştirmesi doğrulanamadı.");
                    if (StringComparer.Ordinal.Equals(legacy.OrderNumber, number))
                    {
                        key = rawKey[..100];
                        var legacyExternalId = order.ExternalId.Length <= 100 ? order.ExternalId : order.ExternalId[..100];
                        if (await repository.OrderExistsAsync(integration.TenantId, integration.Id, legacyExternalId, ct))
                        {
                            return Imported(legacy, false, null);
                        }
                    }
                }
            }
            await using var orderLock = await connections.AcquireTenantLockAsync(integration.TenantId, Orders.OrderService.InvoiceLock(order.OrderNumber ?? externalId), ct, 15_000);
            var draft = await BuildDraftAsync(integration, order, ct);
            var (invoice, created) = await invoices.CreateDraftAsync(draft, key, ct,
                new CustomerCardOptions(
                    (integration.Flag(IntegrationCatalog.SaveCustomer) || integration.Setting(IntegrationCatalog.SaveCustomer) is null) && draft.Customer.TaxId != AnonymousConsumer,
                    order.Customer.EFaturaRegistered is true && draft.Customer.TaxId != AnonymousConsumer ? true : null),
                new InvoiceOrderLink(integration.Id, externalId, order.ExpectedTotal));
            string? warning = null;
            var formalize = order.Formalize == true && integration.Flag(IntegrationCatalog.AllowFormalize);
            var autoSubmit = formalize || (order.Formalize != false && (integration.Flag(IntegrationCatalog.AutoSubmit) || integration.Setting(IntegrationCatalog.AutoSubmit) is null));
            if (created && autoSubmit)
            {
                try
                {
                    invoice = await invoices.SubmitAsync(invoice.Id, ct);
                    if (invoice.Status == DocumentStatus.AwaitingApproval)
                    {
                        warning = await AutoApprovalObstacleAsync(invoice, order, ct);
                    }

                    if (warning is null)
                    {
                        requestContext.SetUser(
                            integration.TenantId,
                            $"entegrasyon:{integration.Name}:{(formalize ? "resmilestirme" : "otomatik-onay")}",
                            prior.Ip,
                            $"GIBFramework-{integration.Kind}",
                            prior.CorrelationId,
                            [Roles.ApiClient]);
                        if (invoice.Status == DocumentStatus.AwaitingApproval)
                        {
                            invoice = await invoices.ApproveAsync(invoice.Id, ct);
                        }
                        if (formalize && invoice.Status == DocumentStatus.Approved)
                        {
                            invoice = await invoices.SignAsync(invoice.Id, ct);
                        }
                    }
                }
                catch (Exception ex) when (ex is ValidationFailedException or ForbiddenOperationException or DomainException or InvalidOperationException or ProviderUnavailableException)
                {
                    warning = ex is ValidationFailedException v ? string.Join(" | ", v.Details.DefaultIfEmpty(v.Message)) : ex.Message;
                }
            }

            return Imported(invoice, created, warning);
        }
        catch (Exception ex) when (ex is ValidationFailedException or DomainException or ForbiddenOperationException or NotFoundException or ConflictException)
        {
            var details = ex is ValidationFailedException v ? string.Join(" | ", v.Details.DefaultIfEmpty(v.Message)) : ex.Message;
            return new ImportResult(DeliveryStatus.Failed, 422, new { error = ex.Message, details }, details, null);
        }
        finally
        {
            if (prior.IsSystem) requestContext.UseSystem(prior.TenantId, prior.CorrelationId);
            else requestContext.SetUser(prior.TenantId, prior.UserId, prior.Ip, prior.UserAgent, prior.CorrelationId, prior.Roles);
        }
    }

    private async Task<string?> AutoApprovalObstacleAsync(Invoice invoice, InboundOrder order, CancellationToken ct)
    {
        var policy = await signingPolicies.GetAsync(invoice.TenantId, ct);
        var obstacle = !policy.AutoApprove ? "Otomatik onay kapalı; fatura onay bekliyor."
            : !order.PaymentVerified ? "Kaynak ödemenin alındığını bildirmedi; fatura onay bekliyor."
            : policy.AutoApproveLimit is { } limit && (invoice.Currency != "TRY" || invoice.Totals.PayableAmount > limit) ? "Tutar otomatik onay sınırının dışında; fatura onay bekliyor."
            : string.IsNullOrWhiteSpace(invoice.OrderNumber) ? "Sipariş numarası yok; mükerrer kontrolü yapılamadığı için fatura onay bekliyor."
            : await repository.SimilarInvoiceAsync(invoice.TenantId, invoice.IdempotencyKey, invoice.OrderNumber, invoice.Customer.TaxId, invoice.Totals.PayableAmount, invoice.Currency, clock.UtcNow.AddDays(-90), ct) is { } similar ? $"Aynı sipariş numarası, alıcı ve tutarla {similar} faturası var; olası mükerrer kayıt onay bekliyor."
            : null;
        if (policy.AutoApprove && obstacle is not null)
        {
            await audit.AppendAsync(new AuditEntry("INVOICE_AUTO_APPROVAL_SKIPPED", "Invoice", invoice.Id.ToString(), Data: new { reason = obstacle }), null, ct);
        }

        return obstacle;
    }

    private static ImportResult Imported(Invoice invoice, bool created, string? warning) =>
        new(DeliveryStatus.Succeeded, created ? 201 : 200, new
        {
            ok = true,
            created,
            invoiceId = invoice.Id,
            invoice.DraftNumber,
            status = invoice.Status.ToString(),
            documentType = invoice.DocumentType.ToString(),
            warning,
        }, warning, invoice.Id);

    public async Task RouteAsync(OutboxEventContext evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var list = (await repository.ListAsync(evt.Invoice.TenantId, ct)).Where(i => i.IsActive).ToList();
        if (list.Count == 0)
        {
            return;
        }

        var links = await repository.OrdersForInvoiceAsync(evt.Invoice.TenantId, evt.Invoice.Id, ct);
        var now = clock.UtcNow;
        foreach (var integration in list)
        {
            var orderId = links.Where(l => l.IntegrationId == integration.Id).Select(l => l.ExternalId).FirstOrDefault();
            if (IsHosting(integration.Kind) && orderId is null)
                continue;
            if (integration.Setting(IntegrationCatalog.WebhookUrl) is not null && integration.Events.Contains(evt.EventType, StringComparer.Ordinal))
            {
                await QueueAsync(integration, evt.EventType, JsonDefaults.Serialize(new
                {
                    id = Guid.NewGuid(),
                    @event = evt.EventType,
                    sequence = evt.Id,
                    createdAt = now,
                    tenantId = integration.TenantId,
                    data = Payload(evt, orderId, evt.PublicLink.Length > 0 ? documents.PublicLink(evt.Invoice.TenantId, evt.Invoice.Id, InvoiceDocumentService.ArchiveLinkLifetime) : null),
                }), evt.Invoice.Id, orderId, now, evt.Id, ct);
            }

            if (IsMarketplace(integration.Kind) && orderId is not null && evt.EventType == InvoiceEvents.Issued && evt.PublicLink.Length > 0 && evt.Invoice.DocumentNumber is not null
                && (integration.Flag("sendInvoiceLink") || integration.Setting("sendInvoiceLink") is null))
            {
                var i = evt.Invoice;
                await QueueAsync(integration, $"{integration.Kind.ToString().ToLowerInvariant()}.invoice_link", JsonDefaults.Serialize(new MarketplaceInvoiceLink(
                    orderId,
                    i.OrderNumber,
                    documents.PdfLink(i.TenantId, i.Id, InvoiceDocumentService.ArchiveLinkLifetime, directDownload: true),
                    i.DocumentNumber,
                    i.SignedAt ?? i.TransmittedAt ?? now)), i.Id, orderId, now, evt.Id, ct);
            }

            if (integration.Kind == IntegrationKind.WooCommerce && orderId is not null && evt.EventType == InvoiceEvents.Issued && evt.PublicLink.Length > 0
                && (integration.Flag("addOrderNote") || integration.Setting("addOrderNote") is null)
                && !string.IsNullOrEmpty(Secrets(integration).GetValueOrDefault(IntegrationCatalog.ConsumerKey))
                && !string.IsNullOrEmpty(Secrets(integration).GetValueOrDefault(IntegrationCatalog.ConsumerSecret)))
            {
                var i = evt.Invoice;
                var note = $"{InvoiceDocumentService.DocumentTypeLabel(i)} düzenlendi. Belge no: {i.DocumentNumber}, tutar: {InvoiceDocumentService.Money(i.Totals.PayableAmount, i.Currency)}. Erişim kodu: {documents.ResolveAccessCode(i)} · Faturayı görüntüleyin: {evt.PublicLink}";
                await QueueAsync(integration, "woocommerce.order_note", JsonDefaults.Serialize(new { orderId, note, customer_note = true }), i.Id, orderId, now, evt.Id, ct);
            }
        }
    }

    public async Task<int> SendDueAsync(CancellationToken ct)
    {
        await repository.ExpireClaimsAsync(clock.UtcNow, ct);
        var count = 0;
        while (count < 20 && (await repository.ClaimDueDeliveriesAsync(1, clock.UtcNow, TimeSpan.FromMinutes(5), ct)).FirstOrDefault() is { } d)
        {
            await DeliverAsync(d, ct);
            count++;
        }

        return count;
    }

    private static bool IsHosting(IntegrationKind kind) => kind is IntegrationKind.Whmcs or IntegrationKind.WiseCp or IntegrationKind.WooCommerce;

    private async Task DeliverAsync(IntegrationDelivery delivery, CancellationToken ct)
    {
        var integration = await repository.GetAsync(delivery.IntegrationId, delivery.TenantId, ct);
        var now = clock.UtcNow;
        if (integration is null || !integration.IsActive)
        {
            await CompleteAsync(delivery, DeliveryStatus.Ignored, null, null, "Entegrasyon kapalı.", null);
            return;
        }
        if (IsHosting(integration.Kind) && delivery.EventType != "ping" && delivery.ExternalId is null)
        {
            await CompleteAsync(delivery, DeliveryStatus.Ignored, null, null, "Fatura bu entegrasyondan gelmedi.", null);
            return;
        }

        int? status = null;
        string? response = null;
        DateTimeOffset? retryAfter = null;
        try
        {
            if (delivery.EventType.EndsWith(".invoice_link", StringComparison.Ordinal) && IsMarketplace(integration.Kind))
            {
                var link = JsonDefaults.Deserialize<MarketplaceInvoiceLink>(UnprotectPayload(integration, delivery.RequestBody) ?? "{}");
                response = await marketplaces.First(c => c.Kind == integration.Kind).SendInvoiceLinkAsync(integration, Secrets(integration), link, ct);
                status = response.StartsWith("HTTP 409", StringComparison.Ordinal) ? 409 : 200;
            }
            else
            {
                using var request = delivery.EventType == "woocommerce.order_note"
                    ? WooNoteRequest(integration, delivery)
                    : WebhookRequest(integration, delivery);
                using var client = httpFactory.CreateClient(HttpClientName);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(client.Timeout);
                using var http = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                status = (int)http.StatusCode;
                if (!http.IsSuccessStatusCode)
                {
                    var header = http.Headers.RetryAfter;
                    retryAfter = header?.Date ?? (header?.Delta is { } delay ? clock.UtcNow.Add(delay) : null);
                    throw new HttpRequestException($"Karşı sistem HTTP {status} döndürdü.");
                }

            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException or MarketplaceException or CryptographicException or JsonException)
        {
            status ??= (ex as MarketplaceException)?.HttpStatus;
            var uncertain = status is null && ex is HttpRequestException or TaskCanceledException;
            var permanent = uncertain || ex is InvalidOperationException or UriFormatException or CryptographicException or JsonException || ex is MarketplaceException { Transient: false }
                || status is 400 or 401 or 403 or 404 or 410 or 422;
            DateTimeOffset? retry = !permanent && delivery.Attempts < Backoff.Length ? now.Add(Backoff[Math.Clamp(delivery.Attempts - 1, 0, Backoff.Length - 1)]) : null;
            retryAfter ??= ex is MarketplaceException { RetryAfter: { } delay } ? now.Add(delay) : null;
            if (retry is { } next && retryAfter is { } after && after > next) retry = after;
            var error = ex is InvalidOperationException or UriFormatException ? ConfigErrorPrefix + ex.Message
                : uncertain ? "Teslimat sonucu belirsiz. Yeniden göndermeden önce sağlayıcı kaydını doğrulayın."
                : status is { } code ? $"Teslimat HTTP {code} ile sonuçlandı." : "Teslimat gerçekleştirilemedi.";
            Log.DeliveryFailed(logger, delivery.Id, error);
            await CompleteAsync(delivery, retry is null ? DeliveryStatus.Failed : DeliveryStatus.Pending, status, response, error, retry);
            return;
        }

        if (await CompleteAsync(delivery, DeliveryStatus.Succeeded, status, response, null, null))
        {
            await repository.TouchAsync(integration.TenantId, integration.Id, DeliveryDirection.Out, clock.UtcNow, ct);
        }
    }

    private async Task<bool> CompleteAsync(IntegrationDelivery delivery, DeliveryStatus status, int? httpStatus, string? response, string? error, DateTimeOffset? retry)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var completed = await repository.CompleteDeliveryAsync(delivery, status, httpStatus, response, error, retry, clock.UtcNow, deadline.Token);
        if (!completed)
        {
            logger.LogWarning("Teslimat {DeliveryId} için işlem kirası sona erdi.", delivery.Id);
        }

        return completed;
    }

    private HttpRequestMessage WebhookRequest(Integration integration, IntegrationDelivery delivery)
    {
        var url = SafeUri(integration.Setting(IntegrationCatalog.WebhookUrl) ?? throw new InvalidOperationException("Bildirim adresi tanımlı değil."));
        var body = UnprotectPayload(integration, delivery.RequestBody) ?? "{}";
        var timestamp = clock.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var secret = Secrets(integration).GetValueOrDefault(IntegrationCatalog.SigningSecret);
        if (string.IsNullOrEmpty(secret))
            throw new InvalidOperationException("Bildirim imza anahtarı eksik. Entegrasyon ayarlarını yeniden kaydedin.");
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-GibFramework-Event", delivery.EventType);
        request.Headers.Add("X-GibFramework-Delivery", delivery.Id.ToString());
        request.Headers.Add("X-GibFramework-Timestamp", timestamp);
        request.Headers.Add(SignatureHeader, "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}"))));
        return request;
    }

    private HttpRequestMessage WooNoteRequest(Integration integration, IntegrationDelivery delivery)
    {
        var secrets = Secrets(integration);
        var key = secrets.GetValueOrDefault(IntegrationCatalog.ConsumerKey);
        var secret = secrets.GetValueOrDefault(IntegrationCatalog.ConsumerSecret);
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(secret))
        {
            throw new InvalidOperationException("WooCommerce REST API anahtarı (Consumer key / secret) girilmemiş.");
        }

        using var doc = JsonDocument.Parse(UnprotectPayload(integration, delivery.RequestBody) ?? "{}");
        var orderId = doc.RootElement.GetProperty("orderId").GetString();
        if (orderId is not null && orderId.StartsWith("woo-", StringComparison.OrdinalIgnoreCase))
        {
            orderId = orderId[4..];
        }
        var store = (integration.Setting("storeUrl") ?? throw new InvalidOperationException("Mağaza adresi tanımlı değil.")).TrimEnd('/');
        var url = SafeUri($"{store}/wp-json/wc/v3/orders/{Uri.EscapeDataString(orderId ?? string.Empty)}/notes");
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonDefaults.Serialize(new { note = doc.RootElement.GetProperty("note").GetString(), customer_note = true }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{key}:{secret}")));
        return request;
    }

    private Uri SafeUri(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("Adres geçerli bir http(s) URL'si olmalıdır.");
        }

        if (!environment.IsDevelopment() && (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort))
        {
            throw new InvalidOperationException("Bildirim adresi standart HTTPS bağlantı noktasını kullanmalıdır.");
        }

        if (!network.AllowsWebhook(uri.IdnHost))
        {
            throw new InvalidOperationException("Bildirim sunucusu izin verilen hedefler arasında değil. Platform yöneticisi Ayarlar › Güvenlik › Dış bağlantı izinleri sayfasına bu sunucu adını eklemelidir.");
        }

        return uri;
    }

    private async Task QueueAsync(Integration integration, string eventType, string body, Guid invoiceId, string? externalId, DateTimeOffset now, long eventId, CancellationToken ct) =>
        await repository.InsertDeliveryAsync(new IntegrationDelivery
        {
            Id = Guid.CreateVersion7(now),
            OutboxEventId = eventId,
            TenantId = integration.TenantId,
            IntegrationId = integration.Id,
            Direction = DeliveryDirection.Out,
            EventType = eventType,
            Status = DeliveryStatus.Pending,
            RequestBody = ProtectPayload(integration, body),
            InvoiceId = invoiceId,
            ExternalId = externalId,
            CreatedAt = now,
            NextAttemptAt = now,
        }, ct);

    private string ProtectPayload(Integration integration, string body) =>
        "protected:" + _deliveryProtector.CreateProtector(integration.TenantId.ToString("N"), integration.Id.ToString("N")).Protect(body);

    private string? UnprotectPayload(Integration integration, string? body) =>
        body is not null && body.StartsWith("protected:", StringComparison.Ordinal)
            ? _deliveryProtector.CreateProtector(integration.TenantId.ToString("N"), integration.Id.ToString("N")).Unprotect(body["protected:".Length..])
            : body;

    private object Payload(OutboxEventContext evt, string? orderId, string? archiveLink)
    {
        var i = evt.Invoice;
        var accessCode = documents.ResolveAccessCode(i);
        return new
        {
            invoiceId = i.Id,
            documentNumber = i.DocumentNumber,
            draftNumber = i.DraftNumber,
            documentType = i.DocumentType.ToString(),
            status = i.Status.ToString(),
            issueDate = i.IssueDate,
            currency = i.Currency,
            payableAmount = i.Totals.PayableAmount,
            taxExclusiveAmount = i.Totals.TaxExclusiveAmount,
            vatTotal = i.Totals.VatTotal,
            ettn = i.Uuid,
            ettnStatus = Ettn.StatusOf(i).ToString(),
            orderNumber = i.OrderNumber,
            externalOrderId = orderId,
            accessCode,
            customer = new { taxId = i.Customer.TaxId, title = i.Customer.Title, email = i.Customer.Email, phone = i.Customer.Phone },
            note = evt.Note,
            links = new { view = evt.PublicLink, archive = archiveLink, panel = evt.PanelLink },
        };
    }

    private async Task<Invoice> BuildDraftAsync(Integration integration, InboundOrder order, CancellationToken ct)
    {
        var tenant = await tenants.GetAsync(integration.TenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");
        var c = order.Customer;
        var digits = new string([.. (c.TaxId ?? string.Empty).Where(char.IsAsciiDigit)]);
        var taxId = TaxIdentifier.TryParse(digits, out _, out _) ? digits : AnonymousConsumer;
        var person = taxId.Length == 11;
        var name = c.Name?.Trim();
        string? first = null, family = null;
        if (person && !string.IsNullOrWhiteSpace(name))
        {
            var cut = name.LastIndexOf(' ');
            (first, family) = cut > 0 ? (name[..cut], name[(cut + 1)..]) : (name, name);
        }

        var title = person ? name ?? c.Company ?? "Nihai tüketici" : c.Company ?? name ?? "Alıcı";
        if (person && string.IsNullOrWhiteSpace(first))
        {
            (first, family) = ("Nihai", "Tüketici");
        }

        var party = new InvoiceParty
        {
            TaxId = taxId,
            Kind = person ? PartyKind.NaturalPerson : PartyKind.LegalEntity,
            Regime = person ? BookkeepingRegime.NotATaxpayer : BookkeepingRegime.Bilanco,
            Title = Truncate(title, 250),
            FirstName = first is null ? null : Truncate(first, 100),
            FamilyName = family is null ? null : Truncate(family, 100),
            TaxOffice = c.TaxOffice is null ? null : Truncate(c.TaxOffice, 100),
            Street = c.Address is null ? null : Truncate(c.Address, 250),
            District = c.District is null ? null : Truncate(c.District, 100),
            City = Truncate(c.City ?? (string.IsNullOrWhiteSpace(tenant.Profile.City) ? "İstanbul" : tenant.Profile.City), 100),
            PostalCode = c.PostalCode is null ? null : Truncate(new string([.. c.PostalCode.Where(char.IsAsciiDigit)]), 10),
            Country = NormalizeCountry(c.Country),
            Email = MessagingSettingsService.IsEmail(c.Email) ? c.Email : null,
            Phone = c.Phone is null ? null : Truncate(c.Phone, 30),
            Alias = string.IsNullOrWhiteSpace(c.Alias) ? null : Truncate(c.Alias.Trim(), 200),
        };

        var lines = new List<InvoiceLine>();
        var no = 1;
        foreach (var l in order.Lines)
        {
            var divisor = order.PricesIncludeTax ? 1 + (l.VatRate / 100m) : 1m;
            lines.Add(new InvoiceLine
            {
                LineNo = no++,
                Name = Truncate(l.Name, 250),
                Quantity = l.Quantity <= 0 ? 1 : l.Quantity,
                UnitCode = string.IsNullOrWhiteSpace(l.UnitCode) ? "C62" : l.UnitCode,
                UnitPrice = decimal.Round(l.UnitPrice / divisor, 4, MidpointRounding.AwayFromZero),
                DiscountAmount = decimal.Round(l.Discount / divisor, 2, MidpointRounding.AwayFromZero),
                VatRate = l.VatRate,
                VatExemptionCode = l.VatRate == 0 ? "351" : null,
            });
        }

        var profile = order.Scenario?.Trim().ToUpperInvariant() switch
        {
            "TICARIFATURA" or "TICARI" => InvoiceProfile.TICARIFATURA,
            "EARSIVFATURA" or "EARSIV" => InvoiceProfile.EARSIVFATURA,
            "TEMELFATURA" or "TEMEL" => InvoiceProfile.TEMELFATURA,
            _ => InvoiceProfile.TEMELFATURA,
        };
        var tags = (order.Tags ?? [])
            .Select(t => Truncate(t.Trim(), 50))
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(16)
            .ToList();

        return new Invoice
        {
            Currency = order.Currency.ToUpperInvariant(),
            Customer = party,
            Lines = lines,
            Notes = [.. order.Notes.Select(n => Truncate(n, 500))],
            Tags = tags,
            OrderNumber = order.OrderNumber is null ? null : Truncate(order.OrderNumber, 50),
            Profile = profile,
            TypeCode = InvoiceTypeCode.SATIS,
        };
    }

    private static string SignatureName(IntegrationKind kind) => kind switch
    {
        IntegrationKind.WooCommerce => "X-WC-Webhook-Signature",
        IntegrationKind.Shopify => "X-Shopify-Hmac-Sha256",
        _ => SignatureHeader,
    };

    private static bool HasSignatureFormat(IntegrationKind kind, string? signature)
    {
        if (kind is IntegrationKind.WooCommerce or IntegrationKind.Shopify)
            return signature is { Length: 44 }
                && Convert.TryFromBase64String(signature, stackalloc byte[32], out var written) && written == 32;

        return signature is { Length: 71 } && signature.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase)
            && signature.AsSpan(7).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
    }

    private static bool VerifySignature(IntegrationKind kind, string secret, ReadOnlySpan<byte> body, IHeaderDictionary headers)
    {
        var key = Encoding.UTF8.GetBytes(secret);
        var hash = HMACSHA256.HashData(key, body);
        switch (kind)
        {
            case IntegrationKind.WooCommerce:
                return Same(Convert.ToBase64String(hash), headers["X-WC-Webhook-Signature"].FirstOrDefault());
            case IntegrationKind.Shopify:
                return Same(Convert.ToBase64String(hash), headers["X-Shopify-Hmac-Sha256"].FirstOrDefault());
            default:
                var given = headers[SignatureHeader].FirstOrDefault() ?? string.Empty;
                return Same("sha256=" + Convert.ToHexStringLower(hash), given.Trim().ToLowerInvariant());
        }
    }

    private static bool Same(string expected, string? given) =>
        given is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(given.Trim()));

    private void Apply(Integration integration, SaveIntegrationRequest request, Dictionary<string, string> existingSecrets)
    {
        var info = IntegrationCatalog.Get(request.Kind);
        var errors = new List<string>();
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal);
        var secrets = new Dictionary<string, string>(existingSecrets, StringComparer.Ordinal);
        foreach (var field in info.Fields)
        {
            if (field.Type is "secret" or "generated")
            {
                var value = request.Secrets?.GetValueOrDefault(field.Key);
                if (!string.IsNullOrWhiteSpace(value))
                {
                    secrets[field.Key] = value.Trim();
                }

                if (field.Type == "generated" && !secrets.ContainsKey(field.Key))
                {
                    secrets[field.Key] = NewSecret();
                }

                if (field.Required && !secrets.ContainsKey(field.Key))
                {
                    errors.Add($"{field.Label} zorunludur.");
                }

                continue;
            }

            var raw = request.Settings?.GetValueOrDefault(field.Key)?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                raw = field.Default;
            }

            if (field.Required && string.IsNullOrWhiteSpace(raw))
            {
                errors.Add($"{field.Label} zorunludur.");
            }

            if (field.Type == "url" && !string.IsNullOrWhiteSpace(raw)
                && (!Uri.TryCreate(raw, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)))
            {
                errors.Add($"{field.Label} geçerli bir http(s) adresi olmalıdır.");
            }

            if (field.Type == "bool")
            {
                raw = string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
            }

            if (field.Options is { } options && raw is not null && !options.Contains(raw))
            {
                errors.Add($"{field.Label} için geçersiz değer.");
            }

            settings[field.Key] = raw is null ? null : Truncate(raw, 500);
        }

        if (settings.GetValueOrDefault(IntegrationCatalog.AllowFormalize) == "true"
            && !integration.Flag(IntegrationCatalog.AllowFormalize)
            && !context.Roles.Contains(Roles.TenantOwner, StringComparer.Ordinal))
        {
            throw new ForbiddenOperationException("INTEGRATION_FORMALIZE_OWNER", "Otomatik resmileştirme iznini yalnızca Genel Müdür / CEO açabilir.");
        }

        var known = InvoiceEvents.Catalog.Select(e => e.Code).ToHashSet(StringComparer.Ordinal);
        var events = (request.Events ?? []).Where(known.Contains).Distinct(StringComparer.Ordinal).ToList();
        if (errors.Count > 0)
        {
            throw new ValidationFailedException("INTEGRATION_INVALID", "Entegrasyon kaydedilemedi.", errors);
        }
        if (settings.GetValueOrDefault(IntegrationCatalog.WebhookUrl) is not null && !secrets.ContainsKey(IntegrationCatalog.SigningSecret))
            secrets[IntegrationCatalog.SigningSecret] = NewSecret();

        integration.Name = request.Name.Trim();
        integration.IsActive = request.IsActive;
        integration.Settings = settings;
        integration.Events = events;
        integration.SecretsProtected = _protector.Protect(JsonDefaults.Serialize(secrets));
    }

    private Dictionary<string, string> Secrets(Integration integration)
    {
        if (string.IsNullOrEmpty(integration.SecretsProtected))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        try
        {
            return new Dictionary<string, string>(JsonDefaults.Deserialize<Dictionary<string, string>>(_protector.Unprotect(integration.SecretsProtected)), StringComparer.Ordinal);
        }
        catch (CryptographicException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private IntegrationView View(Integration i, IntegrationSetup? setup = null)
    {
        var secrets = Secrets(i);
        var info = IntegrationCatalog.Get(i.Kind);
        return new IntegrationView(i.Id, i.Kind, i.Name, i.IsActive, i.Settings, i.Events,
            info.Fields.Where(f => f.Type is "secret" or "generated").ToDictionary(f => f.Key, f => secrets.ContainsKey(f.Key), StringComparer.Ordinal),
            InboundUrl(i.Id), i.CreatedAt, i.UpdatedAt, i.LastInboundAt, i.LastOutboundAt, setup);
    }

    private async Task<Integration> LoadOwnedAsync(Guid id, CancellationToken ct)
    {
        var integration = await repository.GetAsync(id, context.RequireTenant(), ct);
        return integration is not null && integration.TenantId == context.RequireTenant() ? integration : throw new NotFoundException("Entegrasyon bulunamadı.");
    }

    private Task AuditAsync(Integration integration, string action, CancellationToken ct) =>
        audit.AppendSystemAsync(integration.TenantId, new AuditEntry(action, "Integration", integration.Id.ToString(), "Success",
            new { integration.Kind, integration.Name, integration.IsActive, by = context.UserId }), null, ct);

    private static string NewSecret() => "gfs_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));

    private static string NormalizeCountry(string? country)
    {
        if (string.IsNullOrWhiteSpace(country))
        {
            return "Türkiye";
        }

        var trimmed = country.Trim();
        return trimmed.Equals("TR", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("TUR", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Turkey", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Türkiye", StringComparison.OrdinalIgnoreCase)
            ? "Türkiye"
            : trimmed;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Entegrasyon gönderimi {DeliveryId} başarısız: {Error}")]
        public static partial void DeliveryFailed(ILogger logger, Guid deliveryId, string error);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Pazaryeri eşitlemesi {IntegrationId} başarısız: {Error}")]
        public static partial void SyncFailed(ILogger logger, Guid integrationId, string error);
    }
}

public sealed record OutboxEventContext(long Id, string EventType, Invoice Invoice, string? Note, string PublicLink, string PanelLink);
