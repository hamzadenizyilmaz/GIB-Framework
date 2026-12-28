using Microsoft.Data.SqlClient;

namespace GIBFramework.DAL;

public sealed class ExtensionSchemaService(DatabaseOptions options, ILogger<ExtensionSchemaService> logger)
{
    public async Task EnsureAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return;
        }

        await using var conn = new SqlConnection(options.ConnectionString);
        await conn.OpenAsync(ct);

        const string sql = """
            IF OBJECT_ID(N'dbo.Orders', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.Orders (
                    Id                  uniqueidentifier  NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
                    TenantId            uniqueidentifier  NOT NULL,
                    OrderNumber         nvarchar(64)      NOT NULL,
                    ExternalId          nvarchar(128)     NULL,
                    Channel             nvarchar(40)      NOT NULL,
                    StoreName           nvarchar(150)     NULL,
                    IntegrationId       uniqueidentifier  NULL,
                    Status              nvarchar(40)      NOT NULL,
                    FulfillmentStatus   nvarchar(40)      NOT NULL,
                    InvoiceStatus       nvarchar(40)      NOT NULL,
                    InvoiceId           uniqueidentifier  NULL,
                    CargoShipmentId     uniqueidentifier  NULL,
                    CustomerId          uniqueidentifier  NULL,
                    CustomerTaxId       varchar(11)       NULL,
                    CustomerTitle       nvarchar(250)     NOT NULL,
                    CustomerEmail       nvarchar(200)     NULL,
                    CustomerPhone       nvarchar(40)      NULL,
                    ShippingAddressJson nvarchar(max)     NULL,
                    BillingAddressJson  nvarchar(max)     NULL,
                    Currency            varchar(10)       NOT NULL CONSTRAINT DF_Orders_Currency DEFAULT ('TRY'),
                    Subtotal            decimal(18, 2)    NOT NULL CONSTRAINT DF_Orders_Subtotal DEFAULT (0),
                    TaxTotal            decimal(18, 2)    NOT NULL CONSTRAINT DF_Orders_TaxTotal DEFAULT (0),
                    DiscountTotal       decimal(18, 2)    NOT NULL CONSTRAINT DF_Orders_Discount DEFAULT (0),
                    ShippingCost        decimal(18, 2)    NOT NULL CONSTRAINT DF_Orders_Shipping DEFAULT (0),
                    CostTotal           decimal(18, 2)    NOT NULL CONSTRAINT DF_Orders_Cost DEFAULT (0),
                    CommissionTotal     decimal(18, 2)    NOT NULL CONSTRAINT DF_Orders_Commission DEFAULT (0),
                    RefundAmount        decimal(18, 2)    NOT NULL CONSTRAINT DF_Orders_Refund DEFAULT (0),
                    PayableAmount       decimal(18, 2)    NOT NULL CONSTRAINT DF_Orders_Payable DEFAULT (0),
                    PaymentMethod       nvarchar(80)      NULL,
                    PaymentStatus       nvarchar(40)      NULL,
                    ItemsJson           nvarchar(max)     NOT NULL,
                    HistoryJson         nvarchar(max)     NULL,
                    Notes               nvarchar(max)     NULL,
                    OrderedAt           datetimeoffset(7) NOT NULL,
                    CreatedBy           nvarchar(100)     NOT NULL,
                    CreatedAt           datetimeoffset(7) NOT NULL,
                    UpdatedAt           datetimeoffset(7) NOT NULL
                );
                CREATE INDEX IX_Orders_Tenant_OrderedAt ON dbo.Orders (TenantId, OrderedAt DESC);
                CREATE UNIQUE INDEX UX_Orders_Tenant_Number ON dbo.Orders (TenantId, OrderNumber);
                CREATE UNIQUE INDEX UX_Orders_Tenant_ExternalId ON dbo.Orders (TenantId, ExternalId) WHERE ExternalId IS NOT NULL;
            END;
            ELSE
            BEGIN
                IF COL_LENGTH(N'dbo.Orders', N'CostTotal') IS NULL ALTER TABLE dbo.Orders ADD CostTotal decimal(18, 2) NOT NULL CONSTRAINT DF_Orders_Cost2 DEFAULT (0);
                IF COL_LENGTH(N'dbo.Orders', N'CommissionTotal') IS NULL ALTER TABLE dbo.Orders ADD CommissionTotal decimal(18, 2) NOT NULL CONSTRAINT DF_Orders_Comm2 DEFAULT (0);
                IF COL_LENGTH(N'dbo.Orders', N'RefundAmount') IS NULL ALTER TABLE dbo.Orders ADD RefundAmount decimal(18, 2) NOT NULL CONSTRAINT DF_Orders_Ref2 DEFAULT (0);
                IF COL_LENGTH(N'dbo.Orders', N'HistoryJson') IS NULL ALTER TABLE dbo.Orders ADD HistoryJson nvarchar(max) NULL;
            END;

            IF OBJECT_ID(N'dbo.CargoCarrierDefinitions', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.CargoCarrierDefinitions (
                    Code                     varchar(50)       NOT NULL CONSTRAINT PK_CargoCarrierDefinitions PRIMARY KEY,
                    BrandName                nvarchar(120)     NOT NULL,
                    LegalTitle               nvarchar(300)     NOT NULL,
                    TaxOffice                nvarchar(150)     NULL,
                    TaxId                    varchar(11)       NULL,
                    Website                  nvarchar(200)     NULL,
                    ApiBaseUrl               nvarchar(300)     NULL,
                    TrackingUrlTemplate      nvarchar(400)     NULL,
                    SlugTokens               nvarchar(300)     NULL,
                    KargonomiProviderId      int               NULL,
                    IsAggregator             bit               NOT NULL CONSTRAINT DF_CargoDef_Agg DEFAULT (0),
                    IsDefault                bit               NOT NULL CONSTRAINT DF_CargoDef_Def DEFAULT (0),
                    IsActive                 bit               NOT NULL CONSTRAINT DF_CargoDef_Act DEFAULT (1),
                    AuthType                 varchar(60)       NOT NULL CONSTRAINT DF_CargoDef_Auth DEFAULT ('BearerToken'),
                    RequiredFieldsJson       nvarchar(max)     NULL,
                    SupportsLiveRates        bit               NOT NULL CONSTRAINT DF_CargoDef_LR DEFAULT (0),
                    SupportsDrafts           bit               NOT NULL CONSTRAINT DF_CargoDef_DR DEFAULT (0),
                    SupportsShipmentCreation bit               NOT NULL CONSTRAINT DF_CargoDef_SC DEFAULT (1),
                    SupportsOfficialPdfLabel bit               NOT NULL CONSTRAINT DF_CargoDef_PL DEFAULT (0),
                    SupportsTracking         bit               NOT NULL CONSTRAINT DF_CargoDef_TR DEFAULT (1),
                    SupportsCancellation     bit               NOT NULL CONSTRAINT DF_CargoDef_CN DEFAULT (1),
                    SupportsWebhooks         bit               NOT NULL CONSTRAINT DF_CargoDef_WH DEFAULT (0),
                    OfficialDocsUrl          nvarchar(300)     NULL,
                    IntegrationStatus        varchar(60)       NOT NULL CONSTRAINT DF_CargoDef_St DEFAULT ('CONTRACT_VERIFIED'),
                    SortOrder                int               NOT NULL CONSTRAINT DF_CargoDef_Sort DEFAULT (100),
                    UpdatedAt                datetimeoffset(7) NOT NULL CONSTRAINT DF_CargoDef_Upd DEFAULT (SYSDATETIMEOFFSET())
                );
            END;

            IF OBJECT_ID(N'dbo.CargoCarriers', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.CargoCarriers (
                    Id                  uniqueidentifier  NOT NULL CONSTRAINT PK_CargoCarriers PRIMARY KEY,
                    TenantId            uniqueidentifier  NOT NULL,
                    Code                varchar(50)       NOT NULL,
                    BrandName           nvarchar(120)     NOT NULL,
                    LegalTitle          nvarchar(300)     NOT NULL,
                    TaxOffice           nvarchar(150)     NULL,
                    TaxId               varchar(11)       NULL,
                    Website             nvarchar(200)     NULL,
                    IsAggregator        bit               NOT NULL CONSTRAINT DF_CargoCarriers_Agg DEFAULT (0),
                    IsEnabled           bit               NOT NULL CONSTRAINT DF_CargoCarriers_Enabled DEFAULT (1),
                    IsDefault           bit               NOT NULL CONSTRAINT DF_CargoCarriers_Default DEFAULT (0),
                    ApiBaseUrl          nvarchar(300)     NULL,
                    AccountCode         nvarchar(150)     NULL,
                    ApiKeyProtected     nvarchar(max)     NULL,
                    ApiSecretProtected  nvarchar(max)     NULL,
                    SettingsJson        nvarchar(max)     NULL,
                    SyncedCustomerId    uniqueidentifier  NULL,
                    UpdatedAt           datetimeoffset(7) NOT NULL,
                    CONSTRAINT UQ_CargoCarriers_Tenant_Code UNIQUE (TenantId, Code)
                );
            END;

            IF OBJECT_ID(N'dbo.CargoShipments', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.CargoShipments (
                    Id                  uniqueidentifier  NOT NULL CONSTRAINT PK_CargoShipments PRIMARY KEY,
                    TenantId            uniqueidentifier  NOT NULL,
                    OrderId             uniqueidentifier  NULL,
                    InvoiceId           uniqueidentifier  NULL,
                    CarrierCode         varchar(50)       NOT NULL,
                    CarrierName         nvarchar(150)     NOT NULL,
                    Aggregator          varchar(40)       NOT NULL,
                    ExternalShipmentId  nvarchar(120)     NULL,
                    TrackingNumber      nvarchar(120)     NULL,
                    Barcode             nvarchar(120)     NULL,
                    LabelFormat         varchar(20)       NOT NULL CONSTRAINT DF_CargoShipments_Fmt DEFAULT ('PDF'),
                    LabelUrl            nvarchar(500)     NULL,
                    LabelDataBase64     nvarchar(max)     NULL,
                    LabelMimeType       varchar(60)       NULL,
                    LabelFetchedAt      datetimeoffset(7) NULL,
                    Status              nvarchar(40)      NOT NULL,
                    RemoteStatus        nvarchar(120)     NULL,
                    SenderName          nvarchar(250)     NULL,
                    SenderPhone         nvarchar(40)      NULL,
                    SenderCity          nvarchar(100)     NULL,
                    SenderDistrict      nvarchar(100)     NULL,
                    SenderAddress       nvarchar(500)     NULL,
                    ReceiverName        nvarchar(250)     NOT NULL,
                    ReceiverPhone       nvarchar(40)      NULL,
                    ReceiverEmail       nvarchar(200)     NULL,
                    ReceiverCity        nvarchar(100)     NOT NULL,
                    ReceiverDistrict    nvarchar(100)     NULL,
                    ReceiverAddress     nvarchar(500)     NOT NULL,
                    NotificationSentAt  datetimeoffset(7) NULL,
                    WeightKg            decimal(10, 2)    NOT NULL CONSTRAINT DF_CargoShipments_Wt DEFAULT (1),
                    Desi                decimal(10, 2)    NOT NULL CONSTRAINT DF_CargoShipments_Desi DEFAULT (1),
                    PackageCount        int               NOT NULL CONSTRAINT DF_CargoShipments_Pkg DEFAULT (1),
                    QuotedPrice         decimal(18, 2)    NOT NULL CONSTRAINT DF_CargoShipments_Price DEFAULT (0),
                    ConfirmedPrice      decimal(18, 2)    NULL,
                    ActualCost          decimal(18, 2)    NULL,
                    CancellationReason  nvarchar(400)     NULL,
                    ProviderError       nvarchar(1000)    NULL,
                    Currency            varchar(10)       NOT NULL CONSTRAINT DF_CargoShipments_Cur DEFAULT ('TRY'),
                    QuotesJson          nvarchar(max)     NULL,
                    TrackingHistoryJson nvarchar(max)     NULL,
                    CreatedBy           nvarchar(100)     NOT NULL,
                    CreatedAt           datetimeoffset(7) NOT NULL,
                    UpdatedAt           datetimeoffset(7) NOT NULL
                );
                CREATE INDEX IX_CargoShipments_Tenant_CreatedAt ON dbo.CargoShipments (TenantId, CreatedAt DESC);
                CREATE INDEX IX_CargoShipments_Tenant_Order ON dbo.CargoShipments (TenantId, OrderId);
            END;
            ELSE
            BEGIN
                IF COL_LENGTH(N'dbo.CargoShipments', N'LabelMimeType') IS NULL ALTER TABLE dbo.CargoShipments ADD LabelMimeType varchar(60) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'LabelFetchedAt') IS NULL ALTER TABLE dbo.CargoShipments ADD LabelFetchedAt datetimeoffset(7) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'RemoteStatus') IS NULL ALTER TABLE dbo.CargoShipments ADD RemoteStatus nvarchar(120) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'SenderName') IS NULL ALTER TABLE dbo.CargoShipments ADD SenderName nvarchar(250) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'SenderPhone') IS NULL ALTER TABLE dbo.CargoShipments ADD SenderPhone nvarchar(40) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'SenderCity') IS NULL ALTER TABLE dbo.CargoShipments ADD SenderCity nvarchar(100) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'SenderDistrict') IS NULL ALTER TABLE dbo.CargoShipments ADD SenderDistrict nvarchar(100) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'SenderAddress') IS NULL ALTER TABLE dbo.CargoShipments ADD SenderAddress nvarchar(500) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'ConfirmedPrice') IS NULL ALTER TABLE dbo.CargoShipments ADD ConfirmedPrice decimal(18, 2) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'ActualCost') IS NULL ALTER TABLE dbo.CargoShipments ADD ActualCost decimal(18, 2) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'CancellationReason') IS NULL ALTER TABLE dbo.CargoShipments ADD CancellationReason nvarchar(400) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'ProviderError') IS NULL ALTER TABLE dbo.CargoShipments ADD ProviderError nvarchar(1000) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'ReceiverEmail') IS NULL ALTER TABLE dbo.CargoShipments ADD ReceiverEmail nvarchar(200) NULL;
                IF COL_LENGTH(N'dbo.CargoShipments', N'NotificationSentAt') IS NULL ALTER TABLE dbo.CargoShipments ADD NotificationSentAt datetimeoffset(7) NULL;
            END;

            IF OBJECT_ID(N'dbo.CargoReturnCodes', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.CargoReturnCodes (
                    Id              uniqueidentifier  NOT NULL CONSTRAINT PK_CargoReturnCodes PRIMARY KEY,
                    TenantId        uniqueidentifier  NOT NULL,
                    OrderId         uniqueidentifier  NULL,
                    ShipmentId      uniqueidentifier  NULL,
                    CarrierCode     varchar(50)       NOT NULL,
                    CarrierName     nvarchar(150)     NOT NULL,
                    ReturnCode      nvarchar(120)     NOT NULL,
                    Reason          nvarchar(300)     NULL,
                    CustomerName    nvarchar(250)     NOT NULL,
                    CustomerPhone   nvarchar(40)      NULL,
                    ExpiresAt       datetimeoffset(7) NOT NULL,
                    Status          nvarchar(40)      NOT NULL,
                    CreatedBy       nvarchar(100)     NOT NULL,
                    CreatedAt       datetimeoffset(7) NOT NULL
                );
                CREATE INDEX IX_CargoReturnCodes_Tenant ON dbo.CargoReturnCodes (TenantId, CreatedAt DESC);
            END;

            IF OBJECT_ID(N'dbo.CustomerLedgerEntries', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.CustomerLedgerEntries (
                    Id              uniqueidentifier  NOT NULL CONSTRAINT PK_CustomerLedger PRIMARY KEY,
                    TenantId        uniqueidentifier  NOT NULL,
                    CustomerId      uniqueidentifier  NULL,
                    CustomerTaxId   varchar(11)       NULL,
                    CustomerTitle   nvarchar(250)     NOT NULL,
                    EntryDate       date              NOT NULL,
                    Kind            varchar(30)       NOT NULL,
                    ReferenceType   nvarchar(50)      NULL,
                    ReferenceId     nvarchar(100)     NULL,
                    Description     nvarchar(400)     NOT NULL,
                    Debit           decimal(18, 2)    NOT NULL CONSTRAINT DF_Ledger_Debit DEFAULT (0),
                    Credit          decimal(18, 2)    NOT NULL CONSTRAINT DF_Ledger_Credit DEFAULT (0),
                    Currency        varchar(10)       NOT NULL CONSTRAINT DF_Ledger_Cur DEFAULT ('TRY'),
                    CreatedBy       nvarchar(100)     NOT NULL,
                    CreatedAt       datetimeoffset(7) NOT NULL
                );
                CREATE INDEX IX_Ledger_Tenant_Date ON dbo.CustomerLedgerEntries (TenantId, EntryDate DESC);
            END;

            IF OBJECT_ID(N'dbo.CatalogExtensions', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.CatalogExtensions (
                    Id          uniqueidentifier  NOT NULL CONSTRAINT PK_CatalogExtensions PRIMARY KEY,
                    TenantId    uniqueidentifier  NOT NULL,
                    Kind        varchar(50)       NOT NULL,
                    Name        nvarchar(200)     NOT NULL,
                    Code        nvarchar(100)     NULL,
                    DataJson    nvarchar(max)     NOT NULL,
                    IsActive    bit               NOT NULL CONSTRAINT DF_CatExt_Active DEFAULT (1),
                    CreatedBy   nvarchar(100)     NOT NULL,
                    CreatedAt   datetimeoffset(7) NOT NULL,
                    UpdatedAt   datetimeoffset(7) NOT NULL
                );
                CREATE INDEX IX_CatExt_Tenant_Kind ON dbo.CatalogExtensions (TenantId, Kind);
            END;

            IF OBJECT_ID(N'dbo.SecurityIpBans', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.SecurityIpBans (
                    IpAddress       varchar(45)       NOT NULL CONSTRAINT PK_SecurityIpBans PRIMARY KEY,
                    Reason          nvarchar(400)     NOT NULL,
                    Category        varchar(40)       NOT NULL,
                    HitCount        int               NOT NULL CONSTRAINT DF_SecBan_Hits DEFAULT (1),
                    LastPath        nvarchar(300)     NULL,
                    UserAgent       nvarchar(300)     NULL,
                    IsPermanent     bit               NOT NULL CONSTRAINT DF_SecBan_Perm DEFAULT (0),
                    BannedUntilUtc  datetimeoffset(7) NULL,
                    CreatedBy       nvarchar(100)     NOT NULL,
                    CreatedAt       datetimeoffset(7) NOT NULL
                );
            END;

            IF OBJECT_ID(N'dbo.BackupConfigs', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.BackupConfigs (
                    Id                  uniqueidentifier  NOT NULL CONSTRAINT PK_BackupConfigs PRIMARY KEY,
                    Name                nvarchar(150)     NOT NULL,
                    Provider            varchar(50)       NOT NULL,
                    IsEnabled           bit               NOT NULL CONSTRAINT DF_BackupCfg_Enabled DEFAULT (1),
                    IsDefault           bit               NOT NULL CONSTRAINT DF_BackupCfg_Default DEFAULT (0),
                    ScheduleCron        nvarchar(80)      NULL,
                    RetentionCount      int               NOT NULL CONSTRAINT DF_BackupCfg_Ret DEFAULT (14),
                    IncludeDatabase     bit               NOT NULL CONSTRAINT DF_BackupCfg_Db DEFAULT (1),
                    IncludeVault        bit               NOT NULL CONSTRAINT DF_BackupCfg_Vault DEFAULT (1),
                    IncludeConfig       bit               NOT NULL CONSTRAINT DF_BackupCfg_Cfg DEFAULT (1),
                    EncryptArchive      bit               NOT NULL CONSTRAINT DF_BackupCfg_Enc DEFAULT (1),
                    SettingsJson        nvarchar(max)     NOT NULL,
                    SecretsProtected    nvarchar(max)     NULL,
                    LastRunAt           datetimeoffset(7) NULL,
                    LastStatus          nvarchar(80)      NULL,
                    CreatedBy           nvarchar(100)     NOT NULL,
                    UpdatedAt           datetimeoffset(7) NOT NULL
                );
            END;

            IF OBJECT_ID(N'dbo.BackupRuns', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.BackupRuns (
                    Id              uniqueidentifier  NOT NULL CONSTRAINT PK_BackupRuns PRIMARY KEY,
                    ConfigId        uniqueidentifier  NULL,
                    ConfigName      nvarchar(150)     NOT NULL,
                    Provider        varchar(50)       NOT NULL,
                    Kind            varchar(30)       NOT NULL,
                    Scope           varchar(30)       NOT NULL,
                    Status          varchar(30)       NOT NULL,
                    FileName        nvarchar(250)     NOT NULL,
                    RemoteKey       nvarchar(400)     NULL,
                    SizeBytes       bigint            NOT NULL CONSTRAINT DF_BackupRun_Sz DEFAULT (0),
                    Sha256          varchar(64)       NULL,
                    Encrypted       bit               NOT NULL CONSTRAINT DF_BackupRun_Enc DEFAULT (0),
                    TableCount      int               NOT NULL CONSTRAINT DF_BackupRun_Tbl DEFAULT (0),
                    RecordCount     bigint            NOT NULL CONSTRAINT DF_BackupRun_Rec DEFAULT (0),
                    Details         nvarchar(1000)    NULL,
                    ErrorMessage    nvarchar(1000)    NULL,
                    CreatedBy       nvarchar(100)     NOT NULL,
                    StartedAt       datetimeoffset(7) NOT NULL,
                    CompletedAt     datetimeoffset(7) NULL
                );
                CREATE INDEX IX_BackupRuns_Started ON dbo.BackupRuns (StartedAt DESC);
            END;

            IF OBJECT_ID(N'dbo.ApiProviderProfiles', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.ApiProviderProfiles (
                    Id                      uniqueidentifier  NOT NULL CONSTRAINT PK_ApiProviderProfiles PRIMARY KEY,
                    TenantId                uniqueidentifier  NOT NULL,
                    OwnerUserId             nvarchar(100)     NULL,
                    Name                    nvarchar(120)     NOT NULL,
                    Provider                varchar(50)       NOT NULL,
                    Channel                 varchar(40)       NOT NULL,
                    Environment             varchar(20)       NOT NULL,
                    ContractVersion         varchar(40)       NOT NULL,
                    AccountCode             nvarchar(150)     NULL,
                    SecretProtected         nvarchar(max)     NULL,
                    TaxId                   varchar(11)       NULL,
                    SenderAlias             nvarchar(200)     NULL,
                    ReceiverAlias           nvarchar(200)     NULL,
                    SeriesPrefix            varchar(3)        NULL,
                    EndpointBaseUrl         nvarchar(300)     NULL,
                    CapabilitiesJson        nvarchar(max)     NOT NULL,
                    IsDefault               bit               NOT NULL CONSTRAINT DF_ApiProf_Def DEFAULT (0),
                    IsActive                bit               NOT NULL CONSTRAINT DF_ApiProf_Act DEFAULT (1),
                    LastVerifiedAt          datetimeoffset(7) NULL,
                    LastVerificationStatus  nvarchar(150)     NULL,
                    CreatedBy               nvarchar(100)     NOT NULL,
                    CreatedAt               datetimeoffset(7) NOT NULL,
                    UpdatedAt               datetimeoffset(7) NOT NULL,
                    RowVersion              rowversion        NOT NULL
                );
                CREATE INDEX IX_ApiProviderProfiles_Tenant_Owner ON dbo.ApiProviderProfiles (TenantId, OwnerUserId, IsDefault DESC);
            END;

            IF OBJECT_ID(N'dbo.GibPortalCredentials', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.GibPortalCredentials (
                    TenantId          uniqueidentifier  NOT NULL,
                    Channel           varchar(20)       NOT NULL,
                    Environment       varchar(20)       NOT NULL,
                    UserCode          nvarchar(100)     NOT NULL,
                    PasswordProtected nvarchar(max)     NOT NULL,
                    TokenProtected    nvarchar(max)     NULL,
                    PortalTaxId       varchar(20)       NULL,
                    PortalTitle       nvarchar(300)     NULL,
                    ConnectedBy       nvarchar(150)     NOT NULL,
                    ConnectedByName   nvarchar(200)     NULL,
                    ConnectedAt       datetimeoffset(7) NOT NULL,
                    UpdatedAt         datetimeoffset(7) NOT NULL,
                    CONSTRAINT PK_GibPortalCredentials PRIMARY KEY (TenantId, Channel),
                    CONSTRAINT CK_GibPortalCredentials_Channel CHECK (Channel IN ('EArsiv', 'EFatura'))
                );
            END;

            IF OBJECT_ID(N'dbo.SchemaInfo', N'U') IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 8)
            BEGIN
                INSERT dbo.SchemaInfo (Version, Description)
                VALUES (8, N'Kargo, Siparişler, Raporlar, Cari/Stok Ekleri, Yedekleme ve Gelişmiş Güvenlik tabloları');
            END;

            IF OBJECT_ID(N'dbo.SchemaInfo', N'U') IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 9)
            BEGIN
                INSERT dbo.SchemaInfo (Version, Description)
                VALUES (9, N'ApiProviderProfiles ve ek modül tabloları satır düzeyi güvenliği');
            END;
            """;

        try
        {
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = options.CommandTimeoutSeconds };
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (SqlException ex)
        {
            logger.LogWarning(ex, "Ek modül şeması oluşturulamadı (veritabanı kullanıcısının CREATE TABLE yetkisini veya GIBFramework-Update-v7.5.5.sql betiğini kontrol edin).");
        }

        await IsolatePortalCredentialsAsync(conn, ct);
    }

    private async Task IsolatePortalCredentialsAsync(SqlConnection conn, CancellationToken ct)
    {
        const string sql = """
            DECLARE @policy int = OBJECT_ID(N'dbo.TenantIsolation', N'SP'), @table int = OBJECT_ID(N'dbo.GibPortalCredentials', N'U');
            IF @policy IS NULL OR @table IS NULL
               OR EXISTS (SELECT 1 FROM sys.security_predicates WHERE object_id = @policy AND target_object_id = @table)
                SELECT 1;
            ELSE IF ISNULL(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'ALTER ANY SECURITY POLICY'), 0) <> 1
                SELECT 0;
            ELSE
            BEGIN
                EXEC (N'ALTER SECURITY POLICY dbo.TenantIsolation
                    ADD FILTER PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.GibPortalCredentials,
                    ADD BLOCK PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.GibPortalCredentials AFTER INSERT,
                    ADD BLOCK PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.GibPortalCredentials AFTER UPDATE;');
                SELECT 1;
            END;
            """;
        try
        {
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = options.CommandTimeoutSeconds };
            if (await cmd.ExecuteScalarAsync(ct) is 1) return;
            logger.LogWarning("dbo.GibPortalCredentials satır düzeyi güvenlik kapsamında değil. Yetkili bir hesapla GIBFramework-Update-v7.5.5.sql betiğini çalıştırın.");
        }
        catch (SqlException ex)
        {
            logger.LogWarning(ex, "dbo.GibPortalCredentials satır düzeyi güvenlik kapsamına alınamadı. Yetkili bir hesapla GIBFramework-Update-v7.5.5.sql betiğini çalıştırın.");
        }
    }
}
