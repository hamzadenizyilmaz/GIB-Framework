using System.Text.Json;
using System.Text.Json.Nodes;
using GIBFramework.Infrastructure.Swagger;
using GIBFramework.Middleware;
using GIBFramework.Services.Locations;
using GIBFramework.Services.TaxOffices;
using Microsoft.Extensions.Primitives;

namespace GIBFramework.Infrastructure;

public sealed record AppSectionView(
    string ProductName,
    string PublicUrl,
    string InvoiceViewUrl,
    bool IsolateInvoiceDomain,
    bool ExemptPublicInvoiceFromIpList,
    string AllowedHosts,
    bool SwaggerEnabled);

public sealed record GibPortalSectionView(bool Enabled, bool AllowProduction, int RequestTimeoutSeconds, int SessionIdleMinutes);

public sealed record ProvidersSectionView(string Active, bool PortalOnly, bool GibDirectEnabled, bool SpecialIntegratorMode, int RequestTimeoutSeconds, bool UblRequireSchemaValidation);

public sealed record SigningSectionView(string Mode, string Thumbprint, string StoreLocation, bool RequireMakerChecker);

public sealed record WorkersSectionView(
    bool DispatcherEnabled,
    int DispatcherIntervalSeconds,
    bool ReconciliationEnabled,
    int ReconciliationIntervalMinutes,
    int InDoubtGraceMinutes,
    bool LegalSourceWatcherEnabled,
    int LegalSourceWatcherIntervalHours,
    bool CertificateMonitorEnabled,
    bool MessagingWorkerEnabled,
    int MessagingWorkerIntervalSeconds,
    int MessagingBatchSize,
    int MessagingMaxAttempts,
    int SmtpTimeoutSeconds,
    string NetgsmBaseUrl,
    bool LocationsSyncEnabled,
    int LocationsRequestDelaySeconds,
    int LocationsRetryAfterLimitHours,
    bool TaxOfficesAutoLoad);

public sealed record SystemAppSettingsDto(
    AppSectionView App,
    GibPortalSectionView GibPortal,
    ProvidersSectionView Providers,
    SigningSectionView Signing,
    WorkersSectionView Workers);

public sealed class AppSettingsSync : IDisposable
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly string path;
    private readonly IConfiguration configuration;
    private readonly IHostEnvironment environment;
    private readonly AppOptions app;
    private readonly GibPortalOptions portal;
    private readonly ProviderOptions providers;
    private readonly SigningOptions signing;
    private readonly WorkflowOptions workflow;
    private readonly WorkerOptions workers;
    private readonly MessagingOptions messaging;
    private readonly LocationOptions locations;
    private readonly TaxOfficeOptions taxOffices;
    private readonly UblOptions ubl;
    private readonly ILogger<AppSettingsSync> logger;
    private readonly object gate = new();
    private readonly IDisposable reloadRegistration;

    private string lastSmtpSnapshot;
    private string lastSmsSnapshot;
    private DateTimeOffset? messagingExternalUpdatedAt;

    public AppSettingsSync(
        IHostEnvironment environment,
        IConfiguration configuration,
        AppOptions app,
        GibPortalOptions portal,
        ProviderOptions providers,
        SigningOptions signing,
        WorkflowOptions workflow,
        WorkerOptions workers,
        MessagingOptions messaging,
        LocationOptions locations,
        TaxOfficeOptions taxOffices,
        UblOptions ubl,
        ILogger<AppSettingsSync> logger)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(portal);
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(signing);
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(workers);
        ArgumentNullException.ThrowIfNull(messaging);
        ArgumentNullException.ThrowIfNull(locations);
        ArgumentNullException.ThrowIfNull(taxOffices);
        ArgumentNullException.ThrowIfNull(ubl);
        ArgumentNullException.ThrowIfNull(logger);

        path = Path.Combine(environment.ContentRootPath, "appsettings.json");
        this.environment = environment;
        this.configuration = configuration;
        this.app = app;
        this.portal = portal;
        this.providers = providers;
        this.signing = signing;
        this.workflow = workflow;
        this.workers = workers;
        this.messaging = messaging;
        this.locations = locations;
        this.taxOffices = taxOffices;
        this.ubl = ubl;
        this.logger = logger;

        lastSmtpSnapshot = Snapshot(messaging.Smtp);
        lastSmsSnapshot = Snapshot(messaging.Sms);
        reloadRegistration = ChangeToken.OnChange(configuration.GetReloadToken, OnConfigurationReloaded);
    }

    public DateTimeOffset? MessagingFileLastWriteUtc =>
        File.Exists(path) ? new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero) : null;

    public bool IsMessagingFileNewerThan(DateTimeOffset? dbUpdatedAt)
    {
        if (dbUpdatedAt is null)
        {
            return true;
        }

        if (messagingExternalUpdatedAt is { } ext && ext > dbUpdatedAt.Value)
        {
            return true;
        }

        return MessagingFileLastWriteUtc is { } fileUtc && fileUtc > dbUpdatedAt.Value.AddSeconds(2);
    }

    public SystemAppSettingsDto GetSystemSettings()
    {
        lock (gate)
        {
            var swaggerEnabled = configuration.GetSection(SwaggerOptions.Section).Get<SwaggerOptions>()?.Enabled
                ?? environment.IsDevelopment();
            var allowedHosts = configuration["AllowedHosts"] ?? string.Empty;
            return new SystemAppSettingsDto(
                new AppSectionView(app.ProductName, app.PublicUrl, app.InvoiceViewUrl, app.IsolateInvoiceDomain, app.ExemptPublicInvoiceFromIpList, allowedHosts, swaggerEnabled),
                new GibPortalSectionView(portal.Enabled, portal.AllowProduction, portal.RequestTimeoutSeconds, portal.SessionIdleMinutes),
                new ProvidersSectionView(providers.Active, providers.PortalOnly, providers.GibDirectEnabled, providers.SpecialIntegratorMode, providers.RequestTimeoutSeconds, ubl.RequireSchemaValidation),
                new SigningSectionView(signing.Mode.ToString(), signing.Thumbprint, signing.StoreLocation, workflow.RequireMakerChecker),
                new WorkersSectionView(
                    workers.DispatcherEnabled,
                    workers.DispatcherIntervalSeconds,
                    workers.ReconciliationEnabled,
                    workers.ReconciliationIntervalMinutes,
                    workers.InDoubtGraceMinutes,
                    workers.LegalSourceWatcherEnabled,
                    workers.LegalSourceWatcherIntervalHours,
                    workers.CertificateMonitorEnabled,
                    messaging.WorkerEnabled,
                    messaging.WorkerIntervalSeconds,
                    messaging.BatchSize,
                    messaging.MaxAttempts,
                    messaging.SmtpTimeoutSeconds,
                    messaging.NetgsmBaseUrl,
                    locations.SyncEnabled,
                    locations.RequestDelaySeconds,
                    locations.RetryAfterLimitHours,
                    taxOffices.AutoLoad));
        }
    }

    public SystemAppSettingsDto SaveSystemSettings(SystemAppSettingsDto input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new List<string>();
        var productName = input.App.ProductName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(productName) || productName.Length > 100)
        {
            errors.Add("Ürün adı 1-100 karakter olmalıdır.");
        }

        var publicUrl = input.App.PublicUrl?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(publicUrl) && (!Uri.TryCreate(publicUrl, UriKind.Absolute, out var parsedPublic) || parsedPublic.Scheme is not ("https" or "http")))
        {
            errors.Add("Ana panel adresi geçerli bir HTTP/HTTPS adresi olmalıdır.");
        }

        var invoiceViewUrl = input.App.InvoiceViewUrl?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(invoiceViewUrl) && (!Uri.TryCreate(invoiceViewUrl, UriKind.Absolute, out var parsedInvoiceView) || parsedInvoiceView.Scheme is not ("https" or "http")))
        {
            errors.Add("Müşteri fatura bağlantı adresi geçerli bir HTTP/HTTPS adresi olmalıdır.");
        }

        var activeProvider = input.Providers.Active?.Trim() ?? "Sandbox";
        if (activeProvider is not ("Sandbox" or "GibDirect"))
        {
            errors.Add("Etkin sağlayıcı Sandbox veya GibDirect olmalıdır.");
        }

        if (!Enum.TryParse<SigningMode>(input.Signing.Mode?.Trim(), true, out var signingMode))
        {
            errors.Add("İmza modu DevSelfSigned, WindowsStore veya Pkcs11 olmalıdır.");
        }

        var storeLocation = input.Signing.StoreLocation?.Trim() ?? "LocalMachine";
        if (storeLocation is not ("LocalMachine" or "CurrentUser"))
        {
            errors.Add("Sertifika deposu LocalMachine veya CurrentUser olmalıdır.");
        }

        if (input.GibPortal.RequestTimeoutSeconds is < 5 or > 180)
        {
            errors.Add("GİB Portal zaman aşımı 5-180 saniye olmalıdır.");
        }

        if (input.GibPortal.SessionIdleMinutes is < 1 or > 240)
        {
            errors.Add("GİB Portal oturum süresi 1-240 dakika olmalıdır.");
        }

        if (input.Providers.RequestTimeoutSeconds is < 5 or > 180)
        {
            errors.Add("Sağlayıcı zaman aşımı 5-180 saniye olmalıdır.");
        }

        if (input.Workers.DispatcherIntervalSeconds is < 1 or > 300)
        {
            errors.Add("Fatura gönderim aralığı 1-300 saniye olmalıdır.");
        }

        if (input.Workers.ReconciliationIntervalMinutes is < 1 or > 1440)
        {
            errors.Add("Mutabakat aralığı 1-1440 dakika olmalıdır.");
        }

        if (input.Workers.MessagingWorkerIntervalSeconds is < 2 or > 300)
        {
            errors.Add("Bildirim işçisi aralığı 2-300 saniye olmalıdır.");
        }

        if (input.Workers.MessagingBatchSize is < 1 or > 100)
        {
            errors.Add("Bildirim parti boyutu 1-100 olmalıdır.");
        }

        if (input.Workers.MessagingMaxAttempts is < 1 or > 20)
        {
            errors.Add("Bildirim en fazla deneme sayısı 1-20 olmalıdır.");
        }

        if (input.Workers.SmtpTimeoutSeconds is < 5 or > 180)
        {
            errors.Add("SMTP zaman aşımı 5-180 saniye olmalıdır.");
        }

        var netgsmUrl = input.Workers.NetgsmBaseUrl?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(netgsmUrl, UriKind.Absolute, out var parsedNetgsm) || parsedNetgsm.Scheme != Uri.UriSchemeHttps)
        {
            errors.Add("Netgsm API adresi geçerli bir HTTPS adresi olmalıdır.");
        }

        if (errors.Count > 0)
        {
            throw new ValidationFailedException("SYSTEM_SETTINGS_INVALID", "Sistem ayarları kaydedilemedi.", errors);
        }

        var allowedHosts = input.App.AllowedHosts?.Trim() ?? string.Empty;
        var thumbprint = (input.Signing.Thumbprint ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

        lock (gate)
        {
            app.ProductName = productName;
            app.PublicUrl = publicUrl;
            app.InvoiceViewUrl = invoiceViewUrl;
            app.IsolateInvoiceDomain = input.App.IsolateInvoiceDomain;
            app.ExemptPublicInvoiceFromIpList = input.App.ExemptPublicInvoiceFromIpList;
            portal.Enabled = input.GibPortal.Enabled;
            portal.AllowProduction = input.GibPortal.AllowProduction;
            portal.RequestTimeoutSeconds = input.GibPortal.RequestTimeoutSeconds;
            portal.SessionIdleMinutes = input.GibPortal.SessionIdleMinutes;
            providers.Active = activeProvider;
            providers.PortalOnly = input.Providers.PortalOnly;
            providers.GibDirectEnabled = input.Providers.GibDirectEnabled;
            providers.SpecialIntegratorMode = input.Providers.SpecialIntegratorMode;
            providers.RequestTimeoutSeconds = input.Providers.RequestTimeoutSeconds;
            ubl.RequireSchemaValidation = input.Providers.UblRequireSchemaValidation;
            signing.Mode = signingMode;
            signing.Thumbprint = thumbprint;
            signing.StoreLocation = storeLocation;
            workflow.RequireMakerChecker = input.Signing.RequireMakerChecker;
            workers.DispatcherEnabled = input.Workers.DispatcherEnabled;
            workers.DispatcherIntervalSeconds = input.Workers.DispatcherIntervalSeconds;
            workers.ReconciliationEnabled = input.Workers.ReconciliationEnabled;
            workers.ReconciliationIntervalMinutes = input.Workers.ReconciliationIntervalMinutes;
            workers.InDoubtGraceMinutes = Math.Clamp(input.Workers.InDoubtGraceMinutes, 1, 1440);
            workers.LegalSourceWatcherEnabled = input.Workers.LegalSourceWatcherEnabled;
            workers.LegalSourceWatcherIntervalHours = Math.Clamp(input.Workers.LegalSourceWatcherIntervalHours, 1, 168);
            workers.CertificateMonitorEnabled = input.Workers.CertificateMonitorEnabled;
            messaging.WorkerEnabled = input.Workers.MessagingWorkerEnabled;
            messaging.WorkerIntervalSeconds = input.Workers.MessagingWorkerIntervalSeconds;
            messaging.BatchSize = input.Workers.MessagingBatchSize;
            messaging.MaxAttempts = input.Workers.MessagingMaxAttempts;
            messaging.SmtpTimeoutSeconds = input.Workers.SmtpTimeoutSeconds;
            messaging.NetgsmBaseUrl = netgsmUrl.TrimEnd('/');
            locations.SyncEnabled = input.Workers.LocationsSyncEnabled;
            locations.RequestDelaySeconds = Math.Clamp(input.Workers.LocationsRequestDelaySeconds, 1, 60);
            locations.RetryAfterLimitHours = Math.Clamp(input.Workers.LocationsRetryAfterLimitHours, 1, 48);
            taxOffices.AutoLoad = input.Workers.TaxOfficesAutoLoad;

            UpdateRoot(root =>
            {
                root["AllowedHosts"] = allowedHosts;
                SetSection(root, ["App"], obj =>
                {
                    obj["ProductName"] = app.ProductName;
                    obj["PublicUrl"] = app.PublicUrl;
                    obj["InvoiceViewUrl"] = app.InvoiceViewUrl;
                    obj["IsolateInvoiceDomain"] = app.IsolateInvoiceDomain;
                    obj["ExemptPublicInvoiceFromIpList"] = app.ExemptPublicInvoiceFromIpList;
                });
                SetSection(root, ["Swagger"], obj => obj["Enabled"] = input.App.SwaggerEnabled);
                SetSection(root, ["GibPortal"], obj =>
                {
                    obj["Enabled"] = portal.Enabled;
                    obj["AllowProduction"] = portal.AllowProduction;
                    obj["RequestTimeoutSeconds"] = portal.RequestTimeoutSeconds;
                    obj["SessionIdleMinutes"] = portal.SessionIdleMinutes;
                });
                SetSection(root, ["Providers"], obj =>
                {
                    obj["Active"] = providers.Active;
                    obj["PortalOnly"] = providers.PortalOnly;
                    obj["GibDirectEnabled"] = providers.GibDirectEnabled;
                    obj["SpecialIntegratorMode"] = providers.SpecialIntegratorMode;
                    obj["RequestTimeoutSeconds"] = providers.RequestTimeoutSeconds;
                });
                SetSection(root, ["Ubl"], obj => obj["RequireSchemaValidation"] = ubl.RequireSchemaValidation);
                SetSection(root, ["Signing"], obj =>
                {
                    obj["Mode"] = signing.Mode.ToString();
                    obj["Thumbprint"] = signing.Thumbprint;
                    obj["StoreLocation"] = signing.StoreLocation;
                });
                SetSection(root, ["Workflow"], obj => obj["RequireMakerChecker"] = workflow.RequireMakerChecker);
                SetSection(root, ["Workers"], obj =>
                {
                    obj["DispatcherEnabled"] = workers.DispatcherEnabled;
                    obj["DispatcherIntervalSeconds"] = workers.DispatcherIntervalSeconds;
                    obj["ReconciliationEnabled"] = workers.ReconciliationEnabled;
                    obj["ReconciliationIntervalMinutes"] = workers.ReconciliationIntervalMinutes;
                    obj["InDoubtGraceMinutes"] = workers.InDoubtGraceMinutes;
                    obj["LegalSourceWatcherEnabled"] = workers.LegalSourceWatcherEnabled;
                    obj["LegalSourceWatcherIntervalHours"] = workers.LegalSourceWatcherIntervalHours;
                    obj["CertificateMonitorEnabled"] = workers.CertificateMonitorEnabled;
                });
                SetSection(root, ["Messaging"], obj =>
                {
                    obj["WorkerEnabled"] = messaging.WorkerEnabled;
                    obj["WorkerIntervalSeconds"] = messaging.WorkerIntervalSeconds;
                    obj["BatchSize"] = messaging.BatchSize;
                    obj["MaxAttempts"] = messaging.MaxAttempts;
                    obj["SmtpTimeoutSeconds"] = messaging.SmtpTimeoutSeconds;
                    obj["NetgsmBaseUrl"] = messaging.NetgsmBaseUrl;
                });
                SetSection(root, ["Locations"], obj =>
                {
                    obj["SyncEnabled"] = locations.SyncEnabled;
                    obj["RequestDelaySeconds"] = locations.RequestDelaySeconds;
                    obj["RetryAfterLimitHours"] = locations.RetryAfterLimitHours;
                });
                SetSection(root, ["TaxOffices"], obj => obj["AutoLoad"] = taxOffices.AutoLoad);
            });
        }

        return GetSystemSettings();
    }

    public void SaveSmtp(PlatformSmtpOptions smtp)
    {
        ArgumentNullException.ThrowIfNull(smtp);
        lock (gate)
        {
            messaging.Smtp = smtp;
            lastSmtpSnapshot = Snapshot(smtp);
            messagingExternalUpdatedAt = null;
            UpdateRoot(root => SetSection(root, ["Messaging", "Smtp"], obj =>
            {
                if (smtp.Enabled is { } enabled) obj["Enabled"] = enabled;
                else obj.Remove("Enabled");
                obj["Host"] = smtp.Host;
                obj["Port"] = smtp.Port;
                obj["Security"] = smtp.Security;
                obj["UserName"] = smtp.UserName;
                obj["Password"] = smtp.Password;
                obj["FromAddress"] = smtp.FromAddress;
                obj["FromName"] = smtp.FromName;
                obj["ReplyTo"] = smtp.ReplyTo;
            }));
        }
    }

    public void SaveSms(PlatformSmsOptions sms)
    {
        ArgumentNullException.ThrowIfNull(sms);
        lock (gate)
        {
            messaging.Sms = sms;
            lastSmsSnapshot = Snapshot(sms);
            messagingExternalUpdatedAt = null;
            UpdateRoot(root => SetSection(root, ["Messaging", "Sms"], obj =>
            {
                if (sms.Enabled is { } enabled) obj["Enabled"] = enabled;
                else obj.Remove("Enabled");
                obj["UserCode"] = sms.UserCode;
                obj["Password"] = sms.Password;
                obj["Header"] = sms.Header;
                obj["Encoding"] = sms.Encoding;
            }));
        }
    }

    public void SaveOutboundNetwork(OutboundNetworkSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (gate)
        {
            UpdateRoot(root => SetSection(root, ["OutboundNetwork"], obj =>
            {
                obj["WebhookHosts"] = ToJsonArray(settings.WebhookHosts);
                obj["SmtpHosts"] = ToJsonArray(settings.SmtpHosts);
            }));
        }
    }

    public void SaveIpAccess(IpAccessSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (gate)
        {
            UpdateRoot(root => SetSection(root, ["IpAccess"], obj =>
            {
                obj["Enabled"] = settings.Enabled;
                obj["Allow"] = ToJsonArray(settings.Allow);
                obj["Deny"] = ToJsonArray(settings.Deny);
            }));
        }
    }

    private void OnConfigurationReloaded()
    {
        lock (gate)
        {
            configuration.GetSection(AppOptions.Section).Bind(app);
            configuration.GetSection(GibPortalOptions.Section).Bind(portal);
            configuration.GetSection(ProviderOptions.Section).Bind(providers);
            configuration.GetSection(SigningOptions.Section).Bind(signing);
            configuration.GetSection(WorkflowOptions.Section).Bind(workflow);
            configuration.GetSection(WorkerOptions.Section).Bind(workers);
            configuration.GetSection(LocationOptions.Section).Bind(locations);
            configuration.GetSection(TaxOfficeOptions.Section).Bind(taxOffices);
            configuration.GetSection(UblOptions.Section).Bind(ubl);

            var fresh = configuration.GetSection(MessagingOptions.Section).Get<MessagingOptions>() ?? new MessagingOptions();
            var smtpSnap = Snapshot(fresh.Smtp);
            var smsSnap = Snapshot(fresh.Sms);
            var changed = false;

            if (!string.Equals(smtpSnap, lastSmtpSnapshot, StringComparison.Ordinal))
            {
                messaging.Smtp = fresh.Smtp;
                lastSmtpSnapshot = smtpSnap;
                changed = true;
            }

            if (!string.Equals(smsSnap, lastSmsSnapshot, StringComparison.Ordinal))
            {
                messaging.Sms = fresh.Sms;
                lastSmsSnapshot = smsSnap;
                changed = true;
            }

            messaging.WorkerEnabled = fresh.WorkerEnabled;
            messaging.WorkerIntervalSeconds = fresh.WorkerIntervalSeconds;
            messaging.BatchSize = fresh.BatchSize;
            messaging.MaxAttempts = fresh.MaxAttempts;
            messaging.SmtpTimeoutSeconds = fresh.SmtpTimeoutSeconds;
            messaging.NetgsmBaseUrl = fresh.NetgsmBaseUrl;

            if (changed)
            {
                messagingExternalUpdatedAt = DateTimeOffset.UtcNow;
            }
        }
    }

    private void UpdateRoot(Action<JsonObject> mutate)
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            var raw = File.ReadAllText(path);
            var root = (string.IsNullOrWhiteSpace(raw) ? null : JsonNode.Parse(raw, documentOptions: ReadOptions) as JsonObject)
                ?? new JsonObject();
            mutate(root);
            AtomicFile.WriteText(path, root.ToJsonString(IndentedJson) + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(ex, "appsettings.json güncellenemedi.");
        }
    }

    private static void SetSection(JsonObject root, string[] sectionPath, Action<JsonObject> mutate)
    {
        var cursor = root;
        foreach (var segment in sectionPath)
        {
            if (cursor[segment] is not JsonObject next)
            {
                next = new JsonObject();
                cursor[segment] = next;
            }
            cursor = next;
        }

        mutate(cursor);
    }

    private static JsonArray ToJsonArray(IEnumerable<string> items)
    {
        var arr = new JsonArray();
        foreach (var item in items)
        {
            arr.Add(item);
        }
        return arr;
    }

    private static string Snapshot<T>(T value) => JsonSerializer.Serialize(value);

    public void Dispose() => reloadRegistration.Dispose();
}
