using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GIBFramework.Options;

public sealed class DatabaseOptions
{
    public const string Section = "Database";

    public string ConnectionString { get; set; } = string.Empty;

    public int CommandTimeoutSeconds { get; set; } = 30;
}

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Authority { get; set; } = string.Empty;

    public string Audience { get; set; } = "gibframework-api";

    public string Issuer { get; set; } = string.Empty;

    public string SigningKey { get; set; } = string.Empty;

    public bool DevTokenEnabled { get; set; }

    public int AccessTokenMinutes { get; set; } = 60;
}

public sealed class BootstrapOptions
{
    public const string Section = "Bootstrap";

    public string AdminUserCode { get; set; } = string.Empty;

    public string AdminPassword { get; set; } = string.Empty;

    public bool AdminMustChangePassword { get; set; } = true;
}

public sealed class InstallOptions
{
    public const string Section = "Install";

    public string TokenSha256 { get; set; } = string.Empty;

    public bool IsConfigured => TokenSha256.Length == 64 && TokenSha256.All(Uri.IsHexDigit);
}

public enum GibPortalEnvironment
{
    Test,
    Production,
}

public sealed class GibPortalOptions
{
    public const string Section = "GibPortal";

    public bool Enabled { get; set; } = true;

    public bool AllowProduction { get; set; }

    public string ProductionBaseUrl { get; set; } = "https://earsivportal.efatura.gov.tr";

    public string TestBaseUrl { get; set; } = "https://earsivportaltest.efatura.gov.tr";

    public int RequestTimeoutSeconds { get; set; } = 30;

    public int SessionIdleMinutes { get; set; } = 20;
}

public sealed class SecurityOptions
{
    public const string Section = "Security";

    public string DataProtectionKeysPath { get; set; } = "keys";

    public string InvoiceLinkSigningKey { get; set; } = string.Empty;

    public int LoginRateLimitPerMinute { get; set; } = 10;
}

public sealed class ComplianceOptions
{
    public const string Section = "Compliance";

    public bool AllowUnapprovedRules { get; set; }

    public bool AccountTypeRouting { get; set; } = true;

    public string SeedPath { get; set; } = "DAL/Seed";
}

public sealed class WorkflowOptions
{
    public const string Section = "Workflow";

    public bool RequireMakerChecker { get; set; } = true;

    public string[] SelfApprovalRoles { get; set; } = [Roles.PlatformSuperAdmin, Roles.TenantOwner];
}

public enum SigningMode
{
    DevSelfSigned,
    WindowsStore,
    Pkcs11,
}

public sealed class SigningOptions
{
    public const string Section = "Signing";

    public SigningMode Mode { get; set; } = SigningMode.WindowsStore;

    public string Thumbprint { get; set; } = string.Empty;

    public string StoreLocation { get; set; } = "LocalMachine";

    public int[] ExpiryAlertDays { get; set; } = [90, 60, 30, 15, 7, 1];

    public string[] TrustedRootSha256 { get; set; } = [];

    public string ModuleName { get; set; } = string.Empty;

    public SigningModuleOptions[] Modules { get; set; } = [];

    public int QueueIntervalSeconds { get; set; } = 15;

    public bool Trusts(X509Certificate2 root)
    {
        var hash = root.GetCertHashString(HashAlgorithmName.SHA256);
        return KamuSmRoots.Contains(hash, StringComparer.Ordinal) || TrustedRootSha256.Contains(hash, StringComparer.OrdinalIgnoreCase);
    }

    // sertifikalar.kamusm.gov.tr: Kurumsal Kök S1-S2 (mali mühür), Kök S6-S7 (nitelikli e-imza)
    private static readonly string[] KamuSmRoots =
    [
        "DC2C797EAD271A061178FBF554F56A53BDBF8D54727D7C3A885E209A73D52AA8",
        "82F01501CD76672C343502E0835EE9F0DC8D9FDBECDC6955A4304659A331393B",
        "AA466D3B528DC947C7E1DCA594C0DEB4A1D2B987C119125FCD7435DE92A23C60",
        "23044F859844C23A2D082E518627FE8D69F5B21A7F7AF30CE204434C4055387D",
    ];
}

public sealed class SigningModuleOptions
{
    public string Name { get; set; } = string.Empty;
    public string LibraryPath { get; set; } = string.Empty;
    public string TokenSerial { get; set; } = string.Empty;
    public string TokenLabel { get; set; } = string.Empty;
    public string PinVariable { get; set; } = string.Empty;
}

public sealed class EvidenceVaultOptions
{
    public const string Section = "EvidenceVault";

    public string RootPath { get; set; } = "evidence";
}

public sealed class ProviderOptions
{
    public const string Section = "Providers";

    public string Active { get; set; } = "Sandbox";

    public bool PortalOnly { get; set; }

    public bool GibDirectEnabled { get; set; }

    public GibPortalEnvironment GibDirectEnvironment { get; set; } = GibPortalEnvironment.Test;

    public int RequestTimeoutSeconds { get; set; } = 30;

    public string[] SandboxRegisteredTaxpayers { get; set; } = [];
}

public sealed class UblOptions
{
    public const string Section = "Ubl";

    public string SchemaDirectory { get; set; } = string.Empty;

    public bool RequireSchemaValidation { get; set; } = true;
    public string SchemaVersion { get; set; } = string.Empty;
    public string SchemaSha256 { get; set; } = string.Empty;
    public string SchematronPath { get; set; } = string.Empty;
    public string SchematronSha256 { get; set; } = string.Empty;

    public void UseInstalledPackage(string contentRoot)
    {
        RequireSchemaValidation = true;
        if (!string.IsNullOrWhiteSpace(SchemaSha256) || !string.IsNullOrWhiteSpace(SchematronPath))
        {
            return;
        }

        var root = Path.Combine(contentRoot, "DAL", "Gib");
        var path = Path.Combine(root, "manifest.json");
        SchemaDirectory = string.Empty;
        if (!File.Exists(path))
        {
            return;
        }

        using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var schematron = manifest.RootElement.GetProperty("compiledSchematron");
        SchemaDirectory = Path.Combine(root, "xsd");
        SchemaVersion = manifest.RootElement.GetProperty("schemaVersion").GetString() ?? string.Empty;
        SchemaSha256 = manifest.RootElement.GetProperty("schemaDirectorySha256").GetString() ?? string.Empty;
        SchematronPath = Path.GetFullPath(schematron.GetProperty("relativePath").GetString() ?? string.Empty, root);
        SchematronSha256 = schematron.GetProperty("sha256").GetString() ?? string.Empty;
    }
}

public sealed class WorkerOptions
{
    public const string Section = "Workers";

    public bool DispatcherEnabled { get; set; } = true;

    public int DispatcherIntervalSeconds { get; set; } = 15;

    public bool ReconciliationEnabled { get; set; } = true;

    public int ReconciliationIntervalMinutes { get; set; } = 15;

    public bool EArchiveReportEnabled { get; set; } = true;

    public int InDoubtGraceMinutes { get; set; } = 60;

    public bool LegalSourceWatcherEnabled { get; set; }

    public int LegalSourceWatcherIntervalHours { get; set; } = 24;

    public bool CertificateMonitorEnabled { get; set; } = true;
}

public sealed class AppOptions
{
    public const string Section = "App";

    public string ProductName { get; set; } = "GIB Framework";

    public string PublicUrl { get; set; } = "https://framework.hamzadenizyilmaz.com.tr";

    public string InvoiceViewUrl { get; set; } = string.Empty;

    public bool IsolateInvoiceDomain { get; set; } = true;

    public bool ExemptPublicInvoiceFromIpList { get; set; } = true;

    public string BaseUrl => PublicUrl.TrimEnd('/');

    public string PublicInvoiceBaseUrl => string.IsNullOrWhiteSpace(InvoiceViewUrl)
        ? BaseUrl
        : InvoiceViewUrl.Trim().TrimEnd('/');
}

public sealed class PlatformSmtpOptions
{
    public bool? Enabled { get; set; }

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 587;

    public string Security { get; set; } = "StartTls";

    public string UserName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = "GIB Framework";

    public string ReplyTo { get; set; } = string.Empty;
}

public sealed class PlatformSmsOptions
{
    public bool? Enabled { get; set; }

    public string UserCode { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string Header { get; set; } = string.Empty;

    public string Encoding { get; set; } = "TR";
}

public sealed class MessagingOptions
{
    public const string Section = "Messaging";

    public bool WorkerEnabled { get; set; } = true;

    public int WorkerIntervalSeconds { get; set; } = 10;

    public int BatchSize { get; set; } = 20;

    public int MaxAttempts { get; set; } = 6;

    public int SmtpTimeoutSeconds { get; set; } = 30;

    public string NetgsmBaseUrl { get; set; } = "https://api.netgsm.com.tr";

    public PlatformSmtpOptions Smtp { get; set; } = new();

    public PlatformSmsOptions Sms { get; set; } = new();
}

public sealed class MarketplaceOptions
{
    public const string Section = "Marketplaces";

    public string TrendyolBaseUrl { get; set; } = string.Empty;

    public string HepsiburadaBaseUrl { get; set; } = string.Empty;

    public string N11RestUrl { get; set; } = "https://api.n11.com/rest";

    public string N11InvoiceSoapUrl { get; set; } = "https://api.n11.com/ws/sellerInvoiceService/";
}

public sealed class OutboundNetworkOptions
{
    public const string Section = "OutboundNetwork";
    public string[] WebhookHosts { get; set; } = [];
    public string[] SmtpHosts { get; set; } = [];
}
