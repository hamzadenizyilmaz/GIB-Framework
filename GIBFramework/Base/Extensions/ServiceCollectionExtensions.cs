using GIBFramework.DAL.Messaging;
using GIBFramework.Services.Backup;
using GIBFramework.Services.Cargo;
using GIBFramework.Services.Integrations;
using GIBFramework.Services.Messaging;
using GIBFramework.Services.Orders;
using GIBFramework.Services.Reports;
using GIBFramework.Services.Security;
using Microsoft.AspNetCore.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using GIBFramework.Infrastructure.Swagger;
using GIBFramework.DAL;
using GIBFramework.DAL.Announcements;
using GIBFramework.DAL.Catalog;
using GIBFramework.Services.Locations;
using GIBFramework.DAL.Audit;
using GIBFramework.Controllers;
using GIBFramework.DAL.Compliance;
using GIBFramework.DAL.Identity;
using GIBFramework.DAL.Incoming;
using GIBFramework.DAL.Invoices;
using GIBFramework.DAL.LegalSources;
using GIBFramework.DAL.Sequences;
using GIBFramework.DAL.Tax;
using GIBFramework.DAL.TaxOffices;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.Background;
using GIBFramework.Infrastructure.GibPortal;
using GIBFramework.Infrastructure.Providers;
using GIBFramework.Infrastructure.Signing;
using GIBFramework.Infrastructure.Storage;
using GIBFramework.Infrastructure.Tenancy;
using GIBFramework.Models.Identity;
using GIBFramework.Services.Auth;
using GIBFramework.Services.Compliance;
using GIBFramework.Services.GibPortal;
using GIBFramework.Services.Incoming;
using GIBFramework.Services.Invoices;
using GIBFramework.Services.Qr;
using GIBFramework.Services.Signing;
using GIBFramework.Services.Tax;
using GIBFramework.Services.TaxOffices;
using GIBFramework.Services.Ubl;

namespace GIBFramework.Base.Extensions;

public static class ServiceCollectionExtensions
{
    public const string DemoEnvironment = "Demo";

    public const string AuthSchemeSelector = "GibFramework";

    public static IServiceCollection AddGibFramework(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var database = Bind<DatabaseOptions>(configuration, DatabaseOptions.Section);
        database.ConnectionString = configuration.GetConnectionString("GibFramework") ?? string.Empty;
        services.AddSingleton(database);
        var jwt = services.AddOptionsInstance<JwtOptions>(configuration, JwtOptions.Section);
        var compliance = services.AddOptionsInstance<ComplianceOptions>(configuration, ComplianceOptions.Section);
        services.AddOptionsInstance<WorkflowOptions>(configuration, WorkflowOptions.Section);
        var signing = services.AddOptionsInstance<SigningOptions>(configuration, SigningOptions.Section);
        var vault = services.AddOptionsInstance<EvidenceVaultOptions>(configuration, EvidenceVaultOptions.Section);
        var providers = services.AddOptionsInstance<ProviderOptions>(configuration, ProviderOptions.Section);
        services.AddOptionsInstance<UblOptions>(configuration, UblOptions.Section).UseInstalledPackage(environment.ContentRootPath);
        var workers = services.AddOptionsInstance<WorkerOptions>(configuration, WorkerOptions.Section);
        services.AddOptionsInstance<BootstrapOptions>(configuration, BootstrapOptions.Section);
        services.AddOptionsInstance<InstallOptions>(configuration, InstallOptions.Section);
        services.AddOptionsInstance<DemoOptions>(configuration, DemoOptions.Section);
        var portal = services.AddOptionsInstance<GibPortalOptions>(configuration, GibPortalOptions.Section);
        GibPortalClient.ValidateEndpoints(portal);
        var security = services.AddOptionsInstance<SecurityOptions>(configuration, SecurityOptions.Section);

        var demoHost = environment.IsEnvironment(DemoEnvironment);
        var localMode = environment.IsDevelopment() || demoHost;
        if (!string.IsNullOrWhiteSpace(jwt.Authority) || string.IsNullOrWhiteSpace(jwt.Issuer)
            || Encoding.UTF8.GetByteCount(jwt.SigningKey) < 32)
        {
            throw new InvalidOperationException("Yerel oturum için Jwt:Issuer ve en az 32 baytlık Jwt:SigningKey gereklidir. Jwt:Authority desteklenmez.");
        }
        if (!environment.IsDevelopment()
            && (jwt.DevTokenEnabled || jwt.SigningKey.Contains("DEV-ONLY", StringComparison.Ordinal) || jwt.SigningKey.Length < 32))
        {
            throw new InvalidOperationException(
                "Geliştirme dışı ortamlarda Jwt:DevTokenEnabled kapalı olmalı ve Jwt:SigningKey gizli yönetiminden gelen en az 32 karakterlik bir anahtar olmalıdır.");
        }

        if (!string.IsNullOrWhiteSpace(security.InvoiceLinkSigningKey))
        {
            var invoiceKeyBytes = Encoding.UTF8.GetBytes(security.InvoiceLinkSigningKey);
            var jwtKeyBytes = Encoding.UTF8.GetBytes(jwt.SigningKey);
            if (invoiceKeyBytes.Length < 32
                || (!environment.IsDevelopment() && security.InvoiceLinkSigningKey.Contains("DEV-ONLY", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException(
                    "Security:InvoiceLinkSigningKey en az 32 baytlık rastgele bir gizli anahtar olmalıdır.");
            }

            if (invoiceKeyBytes.Length == jwtKeyBytes.Length
                && CryptographicOperations.FixedTimeEquals(invoiceKeyBytes, jwtKeyBytes))
            {
                throw new InvalidOperationException(
                    "Security:InvoiceLinkSigningKey, Jwt:SigningKey ile aynı olamaz (anahtar ayrımı zorunludur).");
            }
        }
        else if (!localMode)
        {
            throw new InvalidOperationException(
                "Üretim ortamında fatura bağlantıları için Jwt:SigningKey'den bağımsız, en az 32 baytlık Security:InvoiceLinkSigningKey tanımlanmalıdır.");
        }

        if (!localMode && !string.IsNullOrWhiteSpace(database.ConnectionString))
        {
            var sqlBuilder = new SqlConnectionStringBuilder(database.ConnectionString);
            if (sqlBuilder.Encrypt == SqlConnectionEncryptOption.Optional || sqlBuilder.TrustServerCertificate)
            {
                throw new InvalidOperationException(
                    "Üretim ortamında SQL bağlantısında Encrypt=True (veya Strict) olmalı ve TrustServerCertificate=False (sunucu TLS sertifikası doğrulaması açık) olmalıdır.");
            }
        }

        if (!environment.IsDevelopment() && !demoHost && (compliance.AllowUnapprovedRules || signing.Mode == SigningMode.DevSelfSigned))
        {
            throw new InvalidOperationException(
                "Üretim ortamında AllowUnapprovedRules ve DevSelfSigned imza modu kapalı olmalıdır (demo sunucusu için ASPNETCORE_ENVIRONMENT=Demo kullanın).");
        }

        var keysDir = new DirectoryInfo(Path.GetFullPath(security.DataProtectionKeysPath, environment.ContentRootPath));
        var dataProtection = services.AddDataProtection().SetApplicationName("GIB Framework").PersistKeysToFileSystem(keysDir);
        if (OperatingSystem.IsWindows())
        {
            dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);
        }

        services.AddSingleton<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
        services.AddHttpContextAccessor();
        services.AddMemoryCache();
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                http.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName
                    == HooksController.RateLimitPolicy
                ? RateLimitPartition.GetConcurrencyLimiter(HooksController.RateLimitPolicy,
                    _ => new ConcurrencyLimiterOptions { PermitLimit = 32, QueueLimit = 0 })
                : RateLimitPartition.GetNoLimiter("other"));
            o.AddPolicy(AuthController.LoginRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = security.LoginRateLimitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy(UpdatesController.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(30, security.LoginRateLimitPerMinute), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy(InstallController.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy(HooksController.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 240, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy(PublicInvoiceController.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });

        var seedRoot = Path.Combine(AppContext.BaseDirectory, compliance.SeedPath);
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton(RuleEvaluatorRegistry.CreateDefault());
        services.AddSingleton(sp => JsonRuleSetLoader.LoadFromDirectory(seedRoot, sp.GetRequiredService<RuleEvaluatorRegistry>()));
        services.AddSingleton(_ => TaxCatalogLoader.LoadFromDirectory(seedRoot));
        services.AddSingleton<RuleReviewStore>();
        var efatura = services.AddOptionsInstance<EFaturaOptions>(configuration, EFaturaOptions.Section);
        EFaturaOptions.ValidateEndpoints(efatura);
        services.AddSingleton<EFaturaDirectory>();
        services.AddHostedService(sp => sp.GetRequiredService<EFaturaDirectory>());
        services.AddSingleton<ComplianceEngine>();
        services.AddSingleton<TaxEngine>();
        services.AddSingleton<UblInvoiceWriter>();
        services.AddSingleton<UblValidator>();
        services.AddSingleton<QrCodeService>();
        services.AddSingleton<Services.Documents.GibHtmlPdfConverter>();
        services.AddSingleton<TokenService>();

        services.AddSingleton<WebSigningSessionStore>();
        services.AddSingleton<ISigningProvider, WindowsSigningProvider>();
        services.AddSingleton<ISigningProvider>(_ => new Pkcs11SigningProvider(signing));
        services.AddSingleton<SigningProviderFactory>();
        services.AddSingleton<ISigningCertificateProvider>(sp =>
            new DynamicSigningCertificateProvider(
                signing,
                sp.GetRequiredService<IClock>(),
                sp.GetRequiredService<SigningProviderFactory>(),
                sp.GetRequiredService<IHttpContextAccessor>(),
                sp.GetRequiredService<WebSigningSessionStore>()));
        services.AddSingleton<IXmlSigner, XadesSigner>();

        services.AddSingleton<IEvidenceVault>(sp => new FileSystemEvidenceVault(
            Path.GetFullPath(vault.RootPath, environment.ContentRootPath), sp.GetRequiredService<IClock>()));
        services.AddHttpClient(GibDirectSoapClient.HttpClientName, c =>
        {
            c.DefaultRequestHeaders.UserAgent.ParseAdd("GIBFramework-GibDirectSoap/1.0");
            c.MaxResponseContentBufferSize = 32 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }).RemoveAllLoggers();
        services.AddSingleton<GibDirectSoapClient>();
        services.AddHttpClient(TimestampService.HttpClientName, c =>
        {
            c.DefaultRequestHeaders.UserAgent.ParseAdd("GIBFramework-SignaturePki/1.0");
            c.Timeout = TimeSpan.FromSeconds(30);
            c.MaxResponseContentBufferSize = 32 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }).RemoveAllLoggers();
        services.AddSingleton<TimestampSettingsStore>();
        services.AddSingleton<ITimestampService, TimestampService>();
        services.AddSingleton<CertificateEvidenceSource>();
        services.AddSingleton<ICertificateEvidenceSource>(sp => sp.GetRequiredService<CertificateEvidenceSource>());
        services.AddHttpClient(CertificateValidationService.HttpClientName, c =>
        {
            c.DefaultRequestHeaders.UserAgent.ParseAdd("GIBFramework-SignaturePki/1.0");
            c.Timeout = TimeSpan.FromSeconds(10);
            c.MaxResponseContentBufferSize = 32 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<GIBFramework.Infrastructure.OutboundNetwork>().PublicOnlyHandler()).RemoveAllLoggers();
        services.AddSingleton<CertificateValidationService>();
        services.AddSingleton<ArchiveSigner>();
        services.AddScoped<DAL.Signing.SigningRepository>();
        services.AddScoped<SigningPolicyService>();
        services.AddScoped<SigningQueueService>();
        services.AddScoped<SigningDeviceService>();
        services.AddSingleton<Services.EArchive.EArchiveLinkPolicy>();
        services.AddSingleton<Services.EArchive.EArchiveReportValidator>();
        services.AddSingleton<DAL.EArchive.EArchiveReportRepository>();
        services.AddScoped<Services.EArchive.EArchiveReportService>();
        services.AddSingleton<SandboxEDocumentProvider>();
        if (localMode && !providers.PortalOnly)
        {
            services.AddSingleton<IEDocumentProvider>(sp => sp.GetRequiredService<SandboxEDocumentProvider>());
        }
        services.AddSingleton<IEDocumentProvider, GibDirectProvider>();
        services.AddSingleton<ProviderRegistry>();
        services.AddSingleton<IDocumentNumberAllocator, SqlDocumentNumberAllocator>();
        services.AddSingleton<SchemaVerifier>();
        services.AddSingleton<DatabaseInitialization>();
        services.AddHostedService(sp => sp.GetRequiredService<DatabaseInitialization>());
        services.AddSingleton<ReadinessCheck>();
        services.AddSingleton<DatabasePrivilegeCheck>();
        services.AddSingleton<Middleware.UntrustedProxyMonitor>();

        services.AddScoped<RequestTenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<RequestTenantContext>());
        services.AddScoped<SqlConnectionFactory>();
        services.AddScoped<SqlAuditTrail>();
        services.AddScoped<IAuditTrail>(sp => sp.GetRequiredService<SqlAuditTrail>());
        services.AddSingleton<AuditBackgroundQueue>();
        services.AddHostedService(sp => sp.GetRequiredService<AuditBackgroundQueue>());
        services.AddSingleton<WorkerWakeup>();
        services.AddScoped<ITenantRepository, TenantRepository>();
        services.AddSingleton<IInvoiceRepository, InvoiceRepository>();
        services.AddSingleton<IIncomingInvoiceRepository, IncomingInvoiceRepository>();
        services.AddScoped<ITaxOfficeRepository, TaxOfficeRepository>();
        services.AddScoped<ILegalSourceCheckRepository, LegalSourceCheckRepository>();
        services.AddScoped<IAnnouncementRepository, AnnouncementRepository>();
        services.AddScoped<ICustomerRepository, CustomerRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<ITenantSettingsRepository, TenantSettingsRepository>();
        var locationOptions = services.AddOptionsInstance<LocationOptions>(configuration, LocationOptions.Section);
        services.AddHttpClient(TkgmClient.HttpClientName, c =>
        {
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; GIBFramework/1.0)");
            c.MaxResponseContentBufferSize = 4 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
        services.AddSingleton<TkgmClient>();
        services.AddSingleton<LocationSyncState>();
        services.AddScoped<LocationRepository>();
        services.AddScoped<LocationService>();
        if (locationOptions.SyncEnabled && !string.IsNullOrWhiteSpace(database.ConnectionString))
        {
            services.AddHostedService<LocationSyncWorker>();
        }
        services.AddScoped<InvoiceService>();
        services.AddScoped<IncomingInvoiceService>();
        services.AddScoped<TaxOfficeImportService>();
        var taxOfficeOptions = services.AddOptionsInstance<TaxOfficeOptions>(configuration, TaxOfficeOptions.Section);
        services.AddHttpClient(TaxOfficeBootstrapWorker.HttpClientName, c =>
        {
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; GIBFramework/1.0)");
            c.MaxResponseContentBufferSize = 32 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
        if (taxOfficeOptions.AutoLoad && !string.IsNullOrWhiteSpace(database.ConnectionString))
        {
            services.AddHostedService<TaxOfficeBootstrapWorker>();
        }
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<AuthService>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<UserBootstrapper>();
        services.AddScoped<DemoDataSeeder>();

        services.AddSingleton<PortalAutomationPolicy>();
        services.AddTransient<PortalAutomationHandler>();
        services.AddScoped<DAL.GibPortal.GibPortalCredentialRepository>();
        services.AddScoped<Services.Invoices.PortalDocumentImportService>();
        services.AddHttpClient(GibPortalClient.HttpClientName, c =>
        {
            c.DefaultRequestHeaders.Accept.ParseAdd("*/*");
            c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("tr,en-US;q=0.9,en;q=0.8");
            c.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; GIBFramework/1.0)");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
            .AddHttpMessageHandler<PortalAutomationHandler>().RemoveAllLoggers();
        services.AddSingleton<GibPortalClient>();
        services.AddSingleton<GibPortalSessionStore>();
        services.AddScoped<GibPortalService>();

        services.AddHttpClient(EFaturaPortalClient.HttpClientName, c =>
        {
            c.DefaultRequestHeaders.Accept.ParseAdd("*/*");
            c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("tr,en-US;q=0.9,en;q=0.8");
            c.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; GIBFramework/1.0)");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
            .AddHttpMessageHandler<PortalAutomationHandler>().RemoveAllLoggers();
        services.AddSingleton<EFaturaPortalClient>();
        services.AddSingleton<EFaturaPortalSessionStore>();
        services.AddScoped<EFaturaPortalService>();
        services.AddScoped<Services.Providers.ProviderProfileService>();
        services.AddScoped<Services.Providers.GibConnectionResolver>();

        services.AddHttpClient(nameof(LegalSourceWatcher), c =>
        {
            c.Timeout = TimeSpan.FromSeconds(60);
            c.MaxResponseContentBufferSize = 32 * 1024 * 1024;
            c.DefaultRequestHeaders.UserAgent.ParseAdd("GIBFramework-LegalSourceWatcher/1.0");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
        var transmits = providers.GibDirectEnabled || (localMode && !providers.PortalOnly);
        if (transmits && workers.DispatcherEnabled && !string.IsNullOrWhiteSpace(database.ConnectionString))
        {
            services.AddHostedService<DispatcherWorker>();
            services.AddHostedService<SigningWorker>();
        }

        if (transmits && workers.ReconciliationEnabled && !string.IsNullOrWhiteSpace(database.ConnectionString))
        {
            services.AddHostedService<ReconciliationWorker>();
        }

        if (providers.GibDirectEnabled && workers.EArchiveReportEnabled && !string.IsNullOrWhiteSpace(database.ConnectionString))
        {
            services.AddHostedService<EArchiveReportWorker>();
        }

        if (workers.LegalSourceWatcherEnabled)
        {
            services.AddHostedService<LegalSourceWatcher>();
        }

        if (workers.CertificateMonitorEnabled)
        {
            services.AddHostedService<CertificateExpiryMonitor>();
        }

        var updates = services.AddOptionsInstance<UpdateOptions>(configuration, UpdateOptions.Section);
        services.AddSingleton<MaintenanceGate>();
        services.AddSingleton<Services.Updates.UpdateEnvironment>();
        services.AddSingleton<Services.Updates.UpdatePolicyStore>();
        services.AddSingleton<Services.Updates.GitHubReleaseClient>();
        services.AddSingleton<Services.Updates.UpdateService>();
        services.AddHttpClient(Services.Updates.GitHubReleaseClient.HttpClientName, c =>
        {
            c.Timeout = Timeout.InfiniteTimeSpan;
            c.DefaultRequestHeaders.UserAgent.ParseAdd("GIBFramework-Updates/1.0");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            c.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(15) }).RemoveAllLoggers();
        services.Insert(0, ServiceDescriptor.Singleton<IHostedService, InstanceReporter>());
        if (updates.Enabled) services.AddHostedService<UpdateCheckWorker>();

        services.AddScoped<ApiKeyRepository>();
        services.AddScoped<ApiKeyService>();
        services.AddScoped<SecurityPolicyService>();
        services.AddScoped<PasswordResetRequestService>();
        services.AddHostedService<PasswordResetIntakeWorker>();

        services.AddOptionsInstance<AppOptions>(configuration, AppOptions.Section);
        services.AddOptionsInstance<OutboundNetworkOptions>(configuration, OutboundNetworkOptions.Section);
        var messaging = services.AddOptionsInstance<MessagingOptions>(configuration, MessagingOptions.Section);
        services.AddSingleton<GIBFramework.Infrastructure.OutboundNetwork>();
        services.AddHttpClient(NetgsmClient.HttpClientName, c =>
        {
            c.Timeout = TimeSpan.FromSeconds(30);
            c.MaxResponseContentBufferSize = 2 * 1024 * 1024;
            c.DefaultRequestHeaders.UserAgent.ParseAdd("GIBFramework/5.2");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }).RemoveAllLoggers();
        services.AddHttpClient(IntegrationService.HttpClientName, c =>
        {
            c.Timeout = TimeSpan.FromSeconds(20);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("GIBFramework-Webhook/5.2");
        }).ConfigurePrimaryHttpMessageHandler(sp =>
        {
            var network = sp.GetRequiredService<GIBFramework.Infrastructure.OutboundNetwork>();
            return new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                UseCookies = false,
                ConnectCallback = async (connection, ct) =>
                {
                    var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
                    try
                    {
                        await network.ConnectWebhookAsync(socket, connection.DnsEndPoint, ct);
                        return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                },
            };
        }).RemoveAllLoggers();
        services.AddOptionsInstance<MarketplaceOptions>(configuration, MarketplaceOptions.Section);
        services.AddHttpClient(MarketplaceClientBase.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(40))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }).RemoveAllLoggers();
        services.AddSingleton<IMarketplaceClient, TrendyolClient>();
        services.AddSingleton<IMarketplaceClient, HepsiburadaClient>();
        services.AddSingleton<IMarketplaceClient, N11Client>();
        services.AddSingleton<GIBFramework.Infrastructure.AppSettingsSync>();
        services.AddSingleton<NetgsmClient>();
        services.AddSingleton<SmtpMailer>();
        services.AddScoped<OutboxEventRepository>();
        services.AddScoped<MessageRepository>();
        services.AddScoped<TenantLogoRepository>();
        services.AddScoped<IntegrationRepository>();
        services.AddScoped<MessagingSettingsService>();
        services.AddScoped<NotificationService>();
        services.AddScoped<MessageDeliveryService>();
        services.AddScoped<InvoiceDocumentService>();
        services.AddScoped<UserNotifier>();
        services.AddScoped<IntegrationService>();
        services.AddScoped<EventRouter>();
        services.AddScoped<ExtensionSchemaService>();
        services.AddSingleton<SecurityShieldService>();
        services.AddHttpClient("BackupStorage", c => c.Timeout = TimeSpan.FromMinutes(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }).RemoveAllLoggers();
        services.AddHttpClient("CargoApi", c => c.Timeout = TimeSpan.FromSeconds(45))
            .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<GIBFramework.Infrastructure.OutboundNetwork>().PublicOnlyHandler()).RemoveAllLoggers();
        services.AddSingleton<BackupStorageAdapters>();
        services.AddScoped<BackupService>();
        services.AddSingleton<CargoCatalogStore>();
        services.AddSingleton<KargonomiClient>();
        services.AddSingleton<DirectCarrierApiClient>();
        services.AddScoped<CargoService>();
        services.AddScoped<OrderService>();
        services.AddScoped<ReportService>();
        if (!string.IsNullOrWhiteSpace(database.ConnectionString))
        {
            services.AddHostedService<BackupWorker>();
        }
        if (messaging.WorkerEnabled && !string.IsNullOrWhiteSpace(database.ConnectionString))
        {
            services.AddHostedService<MessagingWorker>();
        }
        services.AddAuthentication(o =>
            {
                o.DefaultScheme = AuthSchemeSelector;
                o.DefaultChallengeScheme = AuthSchemeSelector;
            })
            .AddPolicyScheme(AuthSchemeSelector, "JWT veya API anahtarı", o => o.ForwardDefaultSelector = ctx =>
                !ctx.Request.Headers.ContainsKey("Authorization") && ctx.Request.Headers.ContainsKey(ApiKeyAuthenticationHandler.HeaderName)
                    ? ApiKeyAuthenticationHandler.SchemeName : JwtBearerDefaults.AuthenticationScheme)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null)
            .AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                NameClaimType = GibFrameworkClaims.Name,
                RoleClaimType = GibFrameworkClaims.Role,
                ValidateAudience = true,
                ValidAudience = jwt.Audience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(1),
            };

            o.TokenValidationParameters.ValidateIssuer = true;
            o.TokenValidationParameters.ValidIssuer = jwt.Issuer;
            o.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey));
            o.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.HmacSha256];

            o.Events = new JwtBearerEvents
            {
                OnMessageReceived = ctx =>
                {
                    var request = ctx.Request;
                    if (!request.Headers.ContainsKey("Authorization")
                        && !request.Headers.ContainsKey(ApiKeyAuthenticationHandler.HeaderName)
                        && request.Path.StartsWithSegments("/v3/api")
                        && request.Headers[AuthController.PanelHeader].ToString() == "1")
                    {
                        ctx.Token = request.Cookies[AuthController.PanelCookie];
                    }
                    return Task.CompletedTask;
                },
                OnTokenValidated = async ctx =>
                {
                    var stamp = ctx.Principal?.FindFirst(TokenService.SecurityStampClaim)?.Value;
                    var userCode = ctx.Principal?.FindFirst(GibFrameworkClaims.Subject)?.Value;
                    var method = ctx.Principal?.FindFirst(TokenService.AuthMethodClaim)?.Value;
#if DEBUG
                    if (environment.IsDevelopment() && jwt.DevTokenEnabled && method == "dev"
                        && !string.IsNullOrWhiteSpace(userCode))
                    {
                        return;
                    }
#endif

                    if (!Guid.TryParseExact(stamp, "N", out _) || string.IsNullOrWhiteSpace(userCode) || method is not ("pwd" or "mfa"))
                    {
                        ctx.Fail("Oturum kimliği geçersiz.");
                        return;
                    }

                    var current = await ctx.HttpContext.RequestServices.GetRequiredService<IUserRepository>()
                        .GetSecurityStampAsync(userCode, ctx.HttpContext.RequestAborted, localMode ? null : DemoDataSeeder.TenantTaxId);
                    if (current?.ToString("N") != stamp)
                    {
                        ctx.Fail("Oturum geçersiz kılındı.");
                    }
                },
            };
        });

        services.AddAuthorization(o =>
        {
            foreach (var (policy, roles) in Policies.Map)
            {
                o.AddPolicy(policy, p => p.RequireAuthenticatedUser().RequireRole(roles));
            }
        });

        services.AddControllers().ConfigureApiBehaviorOptions(o =>
        {
            o.InvalidModelStateResponseFactory = Middleware.ApiProblem.InvalidModel;
            o.SuppressMapClientErrors = true;
        }).AddJsonOptions(o =>
        {
            o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });
        services.AddGibFrameworkSwagger();

        return services;
    }

    public static void InitializeGibFramework(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = services.GetRequiredService<ComplianceEngine>();
        _ = services.GetRequiredService<TaxEngine>();
        _ = services.GetRequiredService<ProviderRegistry>();
    }

    private static T AddOptionsInstance<T>(this IServiceCollection services, IConfiguration configuration, string section)
        where T : class, new()
    {
        var value = Bind<T>(configuration, section);
        services.AddSingleton(value);
        return value;
    }

    private static T Bind<T>(IConfiguration configuration, string section)
        where T : class, new() => configuration.GetSection(section).Get<T>() ?? new T();
}
