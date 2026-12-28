/* ============================================================================
   GIB Framework — Tam Veritabanı Kurulum Betiği (v7.5.5 / Şema 12)
   Bu betiği boş hedef veritabanında doğrudan çalıştırın (SSMS veya sqlcmd -d <DB>).
   Yerelde yeni veritabanı gerekiyorsa önce CREATE DATABASE [GIBFramework]; oluşturun.
   ============================================================================ */

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.SchemaInfo', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SchemaInfo (
        Version     int               NOT NULL CONSTRAINT PK_SchemaInfo PRIMARY KEY,
        Description nvarchar(200)     NOT NULL,
        InstalledAt datetimeoffset(7) NOT NULL CONSTRAINT DF_SchemaInfo_InstalledAt DEFAULT (SYSDATETIMEOFFSET())
    );
END
GO

IF OBJECT_ID(N'dbo.Tenants', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Tenants (
        Id            uniqueidentifier  NOT NULL CONSTRAINT PK_Tenants PRIMARY KEY,
        Name          nvarchar(250)     NOT NULL,
        TaxId         varchar(11)       NOT NULL,
        ProfileJson   nvarchar(max)     NOT NULL,
        EFaturaPrefix char(3)           NOT NULL,
        EArsivPrefix  char(3)           NOT NULL,
        IsActive      bit               NOT NULL CONSTRAINT DF_Tenants_IsActive DEFAULT (1),
        CreatedAt     datetimeoffset(7) NOT NULL,
        CONSTRAINT UQ_Tenants_TaxId UNIQUE (TaxId)
    );
END
GO

IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Users (
        Id                  uniqueidentifier  NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
        TenantId            uniqueidentifier  NULL CONSTRAINT FK_Users_Tenants REFERENCES dbo.Tenants (Id),
        UserCode            varchar(50)       NOT NULL,
        DisplayName         nvarchar(200)     NOT NULL,
        Email               nvarchar(200)     NULL,
        PasswordHash        nvarchar(500)     NOT NULL,
        RolesCsv            varchar(1000)     NOT NULL,
        IsActive            bit               NOT NULL,
        MustChangePassword  bit               NOT NULL,
        FailedLoginCount    int               NOT NULL CONSTRAINT DF_Users_Failed DEFAULT (0),
        LockoutUntil        datetimeoffset(7) NULL,
        TotpSecretProtected nvarchar(1000)    NULL,
        TotpEnabled         bit               NOT NULL CONSTRAINT DF_Users_Totp DEFAULT (0),
        TotpLastStep        bigint            NULL,
        SecurityStamp       uniqueidentifier  NOT NULL,
        CreatedAt           datetimeoffset(7) NOT NULL,
        UpdatedAt           datetimeoffset(7) NOT NULL,
        LastLoginAt         datetimeoffset(7) NULL,
        CONSTRAINT UQ_Users_UserCode UNIQUE (UserCode)
    );
    CREATE INDEX IX_Users_Tenant ON dbo.Users (TenantId);
END
GO

IF OBJECT_ID(N'dbo.DocumentSequences', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DocumentSequences (
        TenantId     uniqueidentifier  NOT NULL,
        DocumentKind varchar(20)       NOT NULL,
        Prefix       char(3)           NOT NULL,
        FiscalYear   int               NOT NULL,
        LastValue    bigint            NOT NULL,
        UpdatedAt    datetimeoffset(7) NOT NULL,
        CONSTRAINT PK_DocumentSequences PRIMARY KEY (TenantId, DocumentKind, Prefix, FiscalYear),
        CONSTRAINT CK_DocumentSequences_Range CHECK (LastValue BETWEEN 0 AND 999999999)
    );
END
GO

IF OBJECT_ID(N'dbo.Invoices', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Invoices (
        Id                uniqueidentifier  NOT NULL CONSTRAINT PK_Invoices PRIMARY KEY NONCLUSTERED,
        ClusterKey        bigint IDENTITY(1,1) NOT NULL,
        TenantId          uniqueidentifier  NOT NULL CONSTRAINT FK_Invoices_Tenants REFERENCES dbo.Tenants (Id),
        Ettn              uniqueidentifier  NOT NULL,
        DocumentNumber    varchar(16)       NULL,
        DocumentType      varchar(20)       NOT NULL,
        Profile           varchar(20)       NOT NULL,
        TypeCode          varchar(20)       NOT NULL,
        Status            varchar(30)       NOT NULL,
        IssueDate         date              NOT NULL,
        CustomerTaxId     varchar(11)       NOT NULL,
        Currency          char(3)           NOT NULL,
        PayableAmount     decimal(19,4)     NOT NULL,
        IdempotencyKey    nvarchar(100)     NOT NULL,
        ContentJson       nvarchar(max)     NOT NULL,
        DecisionJson      nvarchar(max)     NULL,
        SignedXmlSha256   char(64)          NULL,
        ProviderReference nvarchar(100)     NULL,
        LastError         nvarchar(2000)    NULL,
        CreatedBy         nvarchar(200)     NOT NULL,
        CreatedAt         datetimeoffset(7) NOT NULL,
        ApprovedBy        nvarchar(200)     NULL,
        ApprovedAt        datetimeoffset(7) NULL,
        SignedBy          nvarchar(200)     NULL,
        SignedAt          datetimeoffset(7) NULL,
        TransmittedAt     datetimeoffset(7) NULL,
        UpdatedAt         datetimeoffset(7) NOT NULL,
        RowVersion        rowversion        NOT NULL,
        CONSTRAINT CK_Invoices_Status CHECK (Status IN ('Draft','Validating','Validated','AwaitingApproval','Approved','Signing','Signed',
            'Queued','Transmitting','InDoubt','Sent','Acknowledged','Delivered','Accepted','Rejected','Cancelled','Objected','Failed'))
    );
    CREATE UNIQUE CLUSTERED INDEX CX_Invoices ON dbo.Invoices (ClusterKey);
    CREATE UNIQUE INDEX UX_Invoices_Ettn ON dbo.Invoices (TenantId, Ettn);
    CREATE UNIQUE INDEX UX_Invoices_Idempotency ON dbo.Invoices (TenantId, IdempotencyKey);
    CREATE UNIQUE INDEX UX_Invoices_Number ON dbo.Invoices (TenantId, DocumentType, DocumentNumber) WHERE DocumentNumber IS NOT NULL;
    CREATE INDEX IX_Invoices_Status ON dbo.Invoices (Status, UpdatedAt) INCLUDE (TenantId);
    CREATE INDEX IX_Invoices_TenantDate ON dbo.Invoices (TenantId, IssueDate DESC);
END
GO

IF OBJECT_ID(N'dbo.InvoiceStatusHistory', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.InvoiceStatusHistory (
        Id         bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InvoiceStatusHistory PRIMARY KEY,
        TenantId   uniqueidentifier  NOT NULL,
        InvoiceId  uniqueidentifier  NOT NULL CONSTRAINT FK_InvoiceStatusHistory_Invoices REFERENCES dbo.Invoices (Id),
        FromStatus varchar(30)       NULL,
        ToStatus   varchar(30)       NOT NULL,
        Actor      nvarchar(200)     NOT NULL,
        Note       nvarchar(2000)    NULL,
        At         datetimeoffset(7) NOT NULL
    );
    CREATE INDEX IX_InvoiceStatusHistory_Invoice ON dbo.InvoiceStatusHistory (InvoiceId, Id);
END
GO

IF OBJECT_ID(N'dbo.InvoiceActions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.InvoiceActions (
        Id                uniqueidentifier  NOT NULL CONSTRAINT PK_InvoiceActions PRIMARY KEY,
        TenantId          uniqueidentifier  NOT NULL,
        InvoiceId         uniqueidentifier  NOT NULL CONSTRAINT FK_InvoiceActions_Invoices REFERENCES dbo.Invoices (Id),
        Kind              varchar(20)       NOT NULL,
        Method            nvarchar(50)      NULL,
        ReferenceNumber   nvarchar(100)     NULL,
        NotificationDate  date              NULL,
        Reason            nvarchar(2000)    NOT NULL,
        Status            varchar(20)       NOT NULL,
        RequestedBy       nvarchar(200)     NOT NULL,
        CreatedAt         datetimeoffset(7) NOT NULL,
        ProviderReference nvarchar(100)     NULL
    );
    CREATE INDEX IX_InvoiceActions_Invoice ON dbo.InvoiceActions (InvoiceId);
END
GO

IF OBJECT_ID(N'dbo.AuditEvents', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AuditEvents (
        Sequence      bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditEvents PRIMARY KEY,
        EventId       uniqueidentifier  NOT NULL CONSTRAINT UQ_AuditEvents_EventId UNIQUE,
        TenantId      uniqueidentifier  NOT NULL,
        UserId        nvarchar(200)     NULL,
        ActorType     varchar(20)       NOT NULL,
        Action        varchar(100)      NOT NULL,
        EntityType    varchar(100)      NOT NULL,
        EntityId      nvarchar(100)     NULL,
        TimestampUtc  datetimeoffset(7) NOT NULL,
        Ip            varchar(64)       NULL,
        UserAgent     nvarchar(400)     NULL,
        CorrelationId varchar(100)      NULL,
        TraceId       varchar(100)      NULL,
        Result        varchar(20)       NOT NULL,
        FailureReason nvarchar(2000)    NULL,
        DataJson      nvarchar(max)     NULL,
        PreviousHash  varchar(64)       NOT NULL,
        Hash          char(64)          NOT NULL
    );
    CREATE INDEX IX_AuditEvents_Tenant ON dbo.AuditEvents (TenantId, Sequence);
    CREATE INDEX IX_AuditEvents_Entity ON dbo.AuditEvents (TenantId, EntityId, Sequence);
END
GO

IF OBJECT_ID(N'dbo.IncomingInvoices', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.IncomingInvoices (
        Id               uniqueidentifier  NOT NULL CONSTRAINT PK_IncomingInvoices PRIMARY KEY,
        TenantId         uniqueidentifier  NOT NULL,
        Ettn             uniqueidentifier  NOT NULL,
        DocumentNumber   varchar(16)       NOT NULL,
        Profile          varchar(20)       NOT NULL,
        SupplierTaxId    varchar(11)       NOT NULL,
        SupplierTitle    nvarchar(250)     NOT NULL,
        CustomerTaxId    varchar(11)       NOT NULL,
        IssueDate        date              NOT NULL,
        PayableAmount    decimal(19,4)     NOT NULL,
        Currency         char(3)           NOT NULL,
        Status           varchar(20)       NOT NULL,
        SignaturePresent bit               NOT NULL,
        SignatureValid   bit               NOT NULL,
        IssuesJson       nvarchar(max)     NOT NULL,
        XmlSha256        char(64)          NOT NULL,
        ReceivedVia      varchar(30)       NOT NULL,
        ReceivedAt       datetimeoffset(7) NOT NULL,
        DecidedBy        nvarchar(200)     NULL,
        DecidedAt        datetimeoffset(7) NULL,
        CONSTRAINT UQ_IncomingInvoices_Ettn UNIQUE (TenantId, Ettn)
    );
END
GO

IF OBJECT_ID(N'dbo.TaxOfficeSnapshots', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TaxOfficeSnapshots (
        Id                   uniqueidentifier  NOT NULL CONSTRAINT PK_TaxOfficeSnapshots PRIMARY KEY,
        SourceType           varchar(30)       NOT NULL,
        SourceUrl            nvarchar(1000)    NOT NULL,
        PublishedAt          date              NULL,
        DownloadedAt         datetimeoffset(7) NOT NULL,
        Sha256               char(64)          NOT NULL,
        ParserVersion        varchar(50)       NOT NULL,
        RecordCount          int               NOT NULL,
        PreviousSnapshotId   uniqueidentifier  NULL,
        ImportedBy           nvarchar(200)     NOT NULL,
        ValidationStatus     varchar(20)       NOT NULL,
        ValidationErrorsJson nvarchar(max)     NOT NULL,
        RecordsJson          nvarchar(max)     NOT NULL,
        DiffJson             nvarchar(max)     NOT NULL,
        ApprovedBy           nvarchar(200)     NULL,
        ApprovedAt           datetimeoffset(7) NULL,
        EffectiveFrom        date              NULL
    );
END
GO

IF OBJECT_ID(N'dbo.TaxOffices', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TaxOffices (
        Id               uniqueidentifier NOT NULL CONSTRAINT PK_TaxOffices PRIMARY KEY,
        GibCode          varchar(10)      NOT NULL,
        Name             nvarchar(250)    NOT NULL,
        NormalizedName   nvarchar(250)    NOT NULL,
        SearchKey        nvarchar(250)    NOT NULL,
        OfficeType       varchar(40)      NOT NULL,
        ProvinceCode     varchar(5)       NOT NULL,
        ProvinceName     nvarchar(100)    NOT NULL,
        DistrictName     nvarchar(100)    NULL,
        ParentGibCode    varchar(10)      NULL,
        IsBranch         bit              NOT NULL,
        EffectiveFrom    date             NOT NULL,
        EffectiveTo      date             NULL,
        SourceSnapshotId uniqueidentifier NOT NULL CONSTRAINT FK_TaxOffices_Snapshots REFERENCES dbo.TaxOfficeSnapshots (Id)
    );
    CREATE UNIQUE INDEX UX_TaxOffices_Active ON dbo.TaxOffices (GibCode) WHERE EffectiveTo IS NULL;
    CREATE INDEX IX_TaxOffices_Search ON dbo.TaxOffices (SearchKey);
END
GO

IF OBJECT_ID(N'dbo.LegalSourceChecks', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LegalSourceChecks (
        Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_LegalSourceChecks PRIMARY KEY,
        SourceCode     varchar(50)       NOT NULL,
        Url            nvarchar(1000)    NOT NULL,
        CheckedAt      datetimeoffset(7) NOT NULL,
        HttpStatus     int               NULL,
        Sha256         char(64)          NULL,
        PreviousSha256 char(64)          NULL,
        Changed        bit               NOT NULL,
        Error          nvarchar(2000)    NULL
    );
    CREATE INDEX IX_LegalSourceChecks_Source ON dbo.LegalSourceChecks (SourceCode, Id DESC);
END
GO

IF OBJECT_ID(N'dbo.Announcements', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Announcements (
        Id        uniqueidentifier  NOT NULL CONSTRAINT PK_Announcements PRIMARY KEY,
        Title     nvarchar(200)     NOT NULL,
        Message   nvarchar(4000)    NOT NULL,
        Level     varchar(20)       NOT NULL,
        Audience  varchar(20)       NOT NULL,
        TenantId  uniqueidentifier  NULL CONSTRAINT FK_Announcements_Tenants REFERENCES dbo.Tenants (Id),
        StartsAt  datetimeoffset(7) NOT NULL,
        EndsAt    datetimeoffset(7) NULL,
        IsActive  bit               NOT NULL,
        CreatedBy nvarchar(200)     NOT NULL,
        CreatedAt datetimeoffset(7) NOT NULL,
        UpdatedAt datetimeoffset(7) NOT NULL,
        CONSTRAINT CK_Announcements_Level CHECK (Level IN ('Info','Success','Warning','Danger')),
        CONSTRAINT CK_Announcements_Audience CHECK (Audience IN ('Everyone','Authenticated','Tenant')),
        CONSTRAINT CK_Announcements_Tenant CHECK ((Audience = 'Tenant' AND TenantId IS NOT NULL) OR (Audience <> 'Tenant' AND TenantId IS NULL)),
        CONSTRAINT CK_Announcements_Period CHECK (EndsAt IS NULL OR EndsAt > StartsAt)
    );
    CREATE INDEX IX_Announcements_Active ON dbo.Announcements (IsActive, StartsAt) INCLUDE (EndsAt, Audience, TenantId);
END
GO

IF COL_LENGTH(N'dbo.Invoices', N'DraftNumber') IS NULL
    ALTER TABLE dbo.Invoices ADD DraftNumber varchar(16) NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Invoices_DraftNumber' AND object_id = OBJECT_ID(N'dbo.Invoices'))
    CREATE UNIQUE INDEX UX_Invoices_DraftNumber ON dbo.Invoices (TenantId, DraftNumber) WHERE DraftNumber IS NOT NULL;
GO

IF OBJECT_ID(N'dbo.Customers', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Customers (
        Id                  uniqueidentifier  NOT NULL CONSTRAINT PK_Customers PRIMARY KEY,
        TenantId            uniqueidentifier  NOT NULL CONSTRAINT FK_Customers_Tenants REFERENCES dbo.Tenants (Id),
        TaxId               varchar(11)       NOT NULL,
        Title               nvarchar(250)     NOT NULL,
        FirstName           nvarchar(100)     NULL,
        FamilyName          nvarchar(100)     NULL,
        Regime              varchar(20)       NOT NULL,
        TaxOffice           nvarchar(100)     NULL,
        ProvinceName        nvarchar(100)     NULL,
        DistrictName        nvarchar(100)     NULL,
        NeighborhoodName    nvarchar(150)     NULL,
        Street              nvarchar(250)     NULL,
        BuildingNumber      nvarchar(20)      NULL,
        PostalCode          nvarchar(10)      NULL,
        Country             nvarchar(100)     NOT NULL,
        Email               nvarchar(200)     NULL,
        Phone               nvarchar(30)      NULL,
        IsEFaturaRegistered bit               NOT NULL,
        EFaturaAlias        nvarchar(200)     NULL,
        Notes               nvarchar(1000)    NULL,
        IsActive            bit               NOT NULL,
        CreatedBy           nvarchar(200)     NOT NULL,
        CreatedAt           datetimeoffset(7) NOT NULL,
        UpdatedAt           datetimeoffset(7) NOT NULL,
        CONSTRAINT CK_Customers_TaxId CHECK (LEN(TaxId) IN (10, 11) AND TaxId NOT LIKE '%[^0-9]%')
    );
    CREATE UNIQUE INDEX UX_Customers_TaxId ON dbo.Customers (TenantId, TaxId);
    CREATE INDEX IX_Customers_Title ON dbo.Customers (TenantId, Title);
END
GO

IF OBJECT_ID(N'dbo.Products', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Products (
        Id               uniqueidentifier  NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
        TenantId         uniqueidentifier  NOT NULL CONSTRAINT FK_Products_Tenants REFERENCES dbo.Tenants (Id),
        Code             nvarchar(50)      NULL,
        Name             nvarchar(250)     NOT NULL,
        Description      nvarchar(500)     NULL,
        UnitCode         varchar(10)       NOT NULL,
        UnitPrice        decimal(19,4)     NOT NULL,
        Currency         char(3)           NOT NULL,
        VatRate          decimal(5,2)      NOT NULL,
        VatExemptionCode varchar(10)       NULL,
        WithholdingCode  varchar(10)       NULL,
        IsActive         bit               NOT NULL,
        CreatedAt        datetimeoffset(7) NOT NULL,
        UpdatedAt        datetimeoffset(7) NOT NULL,
        CONSTRAINT CK_Products_Price CHECK (UnitPrice >= 0)
    );
    CREATE INDEX IX_Products_Name ON dbo.Products (TenantId, Name);
END
GO

IF OBJECT_ID(N'dbo.TenantSettings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TenantSettings (
        TenantId     uniqueidentifier  NOT NULL CONSTRAINT PK_TenantSettings PRIMARY KEY
                     CONSTRAINT FK_TenantSettings_Tenants REFERENCES dbo.Tenants (Id),
        SettingsJson nvarchar(max)     NOT NULL,
        UpdatedBy    nvarchar(200)     NOT NULL,
        UpdatedAt    datetimeoffset(7) NOT NULL
    );
END
GO

IF OBJECT_ID(N'dbo.ApiKeys', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ApiKeys (
        Id         uniqueidentifier  NOT NULL CONSTRAINT PK_ApiKeys PRIMARY KEY,
        TenantId   uniqueidentifier  NOT NULL CONSTRAINT FK_ApiKeys_Tenants REFERENCES dbo.Tenants (Id),
        Name       nvarchar(100)     NOT NULL,
        Prefix     varchar(16)       NOT NULL,
        KeyHash    char(64)          NOT NULL,
        RolesJson  nvarchar(1000)    NOT NULL,
        CreatedBy  nvarchar(200)     NOT NULL,
        CreatedAt  datetimeoffset(7) NOT NULL,
        ExpiresAt  datetimeoffset(7) NULL,
        LastUsedAt datetimeoffset(7) NULL,
        RevokedAt  datetimeoffset(7) NULL,
        RevokedBy  nvarchar(200)     NULL
    );
    CREATE UNIQUE INDEX UX_ApiKeys_Prefix ON dbo.ApiKeys (Prefix);
    CREATE INDEX IX_ApiKeys_Tenant ON dbo.ApiKeys (TenantId);
END
GO

IF OBJECT_ID(N'dbo.Provinces', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Provinces (
        Id                int               NOT NULL CONSTRAINT PK_Provinces PRIMARY KEY,
        PlateCode         tinyint           NOT NULL,
        Name              nvarchar(100)     NOT NULL,
        DistrictsLoadedAt datetimeoffset(7) NULL
    );
    CREATE UNIQUE INDEX UX_Provinces_Plate ON dbo.Provinces (PlateCode);
END
GO

IF OBJECT_ID(N'dbo.Districts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Districts (
        Id                    int               NOT NULL CONSTRAINT PK_Districts PRIMARY KEY,
        ProvinceId            int               NOT NULL CONSTRAINT FK_Districts_Provinces REFERENCES dbo.Provinces (Id),
        Name                  nvarchar(100)     NOT NULL,
        NeighborhoodsLoadedAt datetimeoffset(7) NULL
    );
    CREATE INDEX IX_Districts_Province ON dbo.Districts (ProvinceId, Name);
END
GO

IF OBJECT_ID(N'dbo.Neighborhoods', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Neighborhoods (
        Id         int           NOT NULL CONSTRAINT PK_Neighborhoods PRIMARY KEY,
        DistrictId int           NOT NULL CONSTRAINT FK_Neighborhoods_Districts REFERENCES dbo.Districts (Id),
        Name       nvarchar(150) NOT NULL
    );
    CREATE INDEX IX_Neighborhoods_District ON dbo.Neighborhoods (DistrictId, Name);
END
GO

IF OBJECT_ID(N'dbo.PasswordResetRequests', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PasswordResetRequests (
        Id          uniqueidentifier  NOT NULL CONSTRAINT PK_PasswordResetRequests PRIMARY KEY,
        UserId      uniqueidentifier  NOT NULL CONSTRAINT FK_PasswordResetRequests_Users REFERENCES dbo.Users (Id),
        TenantId    uniqueidentifier  NULL,
        UserCode    nvarchar(50)      NOT NULL,
        Ip          nvarchar(64)      NULL,
        RequestedAt datetimeoffset(7) NOT NULL,
        Status      varchar(20)       NOT NULL,
        HandledBy   nvarchar(200)     NULL,
        HandledAt   datetimeoffset(7) NULL,
        CONSTRAINT CK_PasswordResetRequests_Status CHECK (Status IN ('Open','Done','Dismissed'))
    );
    CREATE INDEX IX_PasswordResetRequests_Open ON dbo.PasswordResetRequests (Status, RequestedAt) INCLUDE (TenantId, UserId);
END
GO

IF COL_LENGTH(N'dbo.Users', N'Phone') IS NULL
    ALTER TABLE dbo.Users ADD Phone varchar(20) NULL;
GO

IF OBJECT_ID(N'dbo.TenantLogos', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TenantLogos (
        TenantId    uniqueidentifier  NOT NULL CONSTRAINT PK_TenantLogos PRIMARY KEY
                    CONSTRAINT FK_TenantLogos_Tenants REFERENCES dbo.Tenants (Id),
        ContentType varchar(50)       NOT NULL,
        Data        varbinary(max)    NOT NULL,
        Sha256      char(64)          NOT NULL,
        UpdatedBy   nvarchar(200)     NOT NULL,
        UpdatedAt   datetimeoffset(7) NOT NULL
    );
END
GO

IF OBJECT_ID(N'dbo.OutboxEvents', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.OutboxEvents (
        Id          bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_OutboxEvents PRIMARY KEY,
        TenantId    uniqueidentifier  NULL,
        EventType   varchar(60)       NOT NULL,
        EntityType  varchar(40)       NOT NULL,
        EntityId    varchar(64)       NOT NULL,
        PayloadJson nvarchar(max)     NOT NULL,
        CreatedAt   datetimeoffset(7) NOT NULL,
        ProcessedAt datetimeoffset(7) NULL,
        Attempts    int               NOT NULL CONSTRAINT DF_OutboxEvents_Attempts DEFAULT (0),
        LastError   nvarchar(2000)    NULL
    );
    CREATE INDEX IX_OutboxEvents_Pending ON dbo.OutboxEvents (Id) WHERE ProcessedAt IS NULL;
END
GO

IF OBJECT_ID(N'dbo.Messages', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Messages (
        Id                uniqueidentifier  NOT NULL CONSTRAINT PK_Messages PRIMARY KEY,
        TenantId          uniqueidentifier  NULL,
        Channel           varchar(10)       NOT NULL,
        Recipient         nvarchar(320)     NOT NULL,
        RecipientName     nvarchar(200)     NULL,
        Subject           nvarchar(400)     NULL,
        Body              nvarchar(max)     NOT NULL,
        TemplateKey       varchar(60)       NULL,
        EntityType        varchar(40)       NULL,
        EntityId          varchar(64)       NULL,
        AttachmentsJson   nvarchar(max)     NULL,
        Status            varchar(12)       NOT NULL,
        Attempts          int               NOT NULL CONSTRAINT DF_Messages_Attempts DEFAULT (0),
        NextAttemptAt     datetimeoffset(7) NOT NULL,
        LastError         nvarchar(2000)    NULL,
        ProviderMessageId nvarchar(200)     NULL,
        CreatedBy         nvarchar(200)     NOT NULL,
        CreatedAt         datetimeoffset(7) NOT NULL,
        SentAt            datetimeoffset(7) NULL,
        CONSTRAINT CK_Messages_Channel CHECK (Channel IN ('Email','Sms')),
        CONSTRAINT CK_Messages_Status CHECK (Status IN ('Queued','Sending','Sent','Failed','Cancelled'))
    );
    CREATE INDEX IX_Messages_Due ON dbo.Messages (Status, NextAttemptAt);
    CREATE INDEX IX_Messages_Tenant ON dbo.Messages (TenantId, CreatedAt DESC);
END
GO

IF OBJECT_ID(N'dbo.Integrations', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Integrations (
        Id               uniqueidentifier  NOT NULL CONSTRAINT PK_Integrations PRIMARY KEY,
        TenantId         uniqueidentifier  NOT NULL CONSTRAINT FK_Integrations_Tenants REFERENCES dbo.Tenants (Id),
        Kind             varchar(30)       NOT NULL,
        Name             nvarchar(100)     NOT NULL,
        IsActive         bit               NOT NULL,
        SettingsJson     nvarchar(max)     NOT NULL,
        SecretsProtected nvarchar(max)     NULL,
        CreatedBy        nvarchar(200)     NOT NULL,
        CreatedAt        datetimeoffset(7) NOT NULL,
        UpdatedAt        datetimeoffset(7) NOT NULL,
        LastInboundAt    datetimeoffset(7) NULL,
        LastOutboundAt   datetimeoffset(7) NULL
    );
    CREATE INDEX IX_Integrations_Tenant ON dbo.Integrations (TenantId);
END
GO

IF OBJECT_ID(N'dbo.IntegrationDeliveries', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.IntegrationDeliveries (
        Id            uniqueidentifier  NOT NULL CONSTRAINT PK_IntegrationDeliveries PRIMARY KEY,
        TenantId      uniqueidentifier  NOT NULL,
        IntegrationId uniqueidentifier  NOT NULL CONSTRAINT FK_IntegrationDeliveries_Integrations REFERENCES dbo.Integrations (Id) ON DELETE CASCADE,
        Direction     varchar(3)        NOT NULL,
        EventType     varchar(60)       NOT NULL,
        Status        varchar(12)       NOT NULL,
        HttpStatus    int               NULL,
        Attempts      int               NOT NULL CONSTRAINT DF_IntegrationDeliveries_Attempts DEFAULT (0),
        NextAttemptAt datetimeoffset(7) NULL,
        RequestBody   nvarchar(max)     NULL,
        ResponseBody  nvarchar(max)     NULL,
        Error         nvarchar(2000)    NULL,
        InvoiceId     uniqueidentifier  NULL,
        ExternalId    nvarchar(100)     NULL,
        CreatedAt     datetimeoffset(7) NOT NULL,
        CompletedAt   datetimeoffset(7) NULL,
        CONSTRAINT CK_IntegrationDeliveries_Direction CHECK (Direction IN ('In','Out')),
        CONSTRAINT CK_IntegrationDeliveries_Status CHECK (Status IN ('Pending','Succeeded','Failed','Ignored'))
    );
    CREATE INDEX IX_IntegrationDeliveries_Due ON dbo.IntegrationDeliveries (Status, NextAttemptAt);
    CREATE INDEX IX_IntegrationDeliveries_Integration ON dbo.IntegrationDeliveries (IntegrationId, CreatedAt DESC);
END
GO

IF OBJECT_ID(N'dbo.IntegrationOrders', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.IntegrationOrders (
        IntegrationId uniqueidentifier  NOT NULL CONSTRAINT FK_IntegrationOrders_Integrations REFERENCES dbo.Integrations (Id) ON DELETE CASCADE,
        ExternalId    nvarchar(100)     NOT NULL,
        TenantId      uniqueidentifier  NOT NULL,
        InvoiceId     uniqueidentifier  NOT NULL,
        CreatedAt     datetimeoffset(7) NOT NULL,
        CONSTRAINT PK_IntegrationOrders PRIMARY KEY (IntegrationId, ExternalId)
    );
    CREATE INDEX IX_IntegrationOrders_Invoice ON dbo.IntegrationOrders (InvoiceId);
END
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

CREATE OR ALTER TRIGGER dbo.TR_Invoices_NoDelete ON dbo.Invoices INSTEAD OF DELETE AS
BEGIN
    THROW 51001, N'Mali belgeler fiziksel olarak silinemez (VUK 253).', 1;
END
GO

CREATE OR ALTER TRIGGER dbo.TR_Invoices_Immutable ON dbo.Invoices AFTER UPDATE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (
        SELECT 1
        FROM inserted i
        JOIN deleted d ON d.Id = i.Id
        WHERE i.TenantId <> d.TenantId
           OR (i.Ettn <> d.Ettn
               AND (d.SignedXmlSha256 IS NOT NULL
                    OR d.Status NOT IN ('Draft','Validating','Validated','AwaitingApproval','Approved','Signing')))
           OR (d.DocumentNumber IS NOT NULL
               AND (d.SignedXmlSha256 IS NOT NULL
                    OR d.Status NOT IN ('Draft','Validating','Validated','AwaitingApproval','Approved','Signing'))
               AND (i.DocumentNumber IS NULL OR i.DocumentNumber <> d.DocumentNumber))
           OR (d.DraftNumber IS NOT NULL AND (i.DraftNumber IS NULL OR i.DraftNumber <> d.DraftNumber))
           OR (d.SignedXmlSha256 IS NOT NULL AND (i.SignedXmlSha256 IS NULL OR i.SignedXmlSha256 <> d.SignedXmlSha256))
           OR (d.Status NOT IN ('Draft','Validating','Validated','AwaitingApproval','Approved','Signing')
               AND (i.ContentJson <> d.ContentJson OR ISNULL(i.DecisionJson, N'') <> ISNULL(d.DecisionJson, N''))))
        THROW 51002, N'İmzalanmış mali belgenin içeriği, ETTN''si veya belge numarası değiştirilemez.', 1;
END
GO

CREATE OR ALTER TRIGGER dbo.TR_InvoiceStatusHistory_AppendOnly ON dbo.InvoiceStatusHistory INSTEAD OF UPDATE, DELETE AS
BEGIN
    THROW 51003, N'Durum geçmişi yalnızca eklenebilir.', 1;
END
GO

CREATE OR ALTER TRIGGER dbo.TR_InvoiceActions_NoDelete ON dbo.InvoiceActions INSTEAD OF DELETE AS
BEGIN
    THROW 51004, N'İptal/itiraz kayıtları silinemez.', 1;
END
GO

CREATE OR ALTER TRIGGER dbo.TR_AuditEvents_AppendOnly ON dbo.AuditEvents INSTEAD OF UPDATE, DELETE AS
BEGIN
    THROW 51005, N'Denetim kayıtları değiştirilemez ve silinemez.', 1;
END
GO

CREATE OR ALTER TRIGGER dbo.TR_IncomingInvoices_NoDelete ON dbo.IncomingInvoices INSTEAD OF DELETE AS
BEGIN
    THROW 51006, N'Gelen mali belgeler silinemez.', 1;
END
GO

CREATE OR ALTER TRIGGER dbo.TR_TaxOffices_History ON dbo.TaxOffices INSTEAD OF DELETE AS
BEGIN
    THROW 51007, N'Vergi dairesi kayıtları silinmez; EffectiveTo ile kapatılır.', 1;
END
GO

CREATE OR ALTER TRIGGER dbo.TR_TaxOffices_CloseOnly ON dbo.TaxOffices AFTER UPDATE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (
        SELECT 1 FROM inserted i JOIN deleted d ON d.Id = i.Id
        WHERE d.EffectiveTo IS NOT NULL
           OR i.GibCode <> d.GibCode OR i.Name <> d.Name OR i.ProvinceCode <> d.ProvinceCode
           OR i.EffectiveFrom <> d.EffectiveFrom OR i.SourceSnapshotId <> d.SourceSnapshotId)
        THROW 51008, N'Vergi dairesi versiyonu yalnızca EffectiveTo ile kapatılabilir.', 1;
END
GO

CREATE OR ALTER TRIGGER dbo.TR_Users_NoDelete ON dbo.Users INSTEAD OF DELETE AS
BEGIN
    THROW 51009, N'Kullanıcılar silinmez; pasifleştirilir.', 1;
END
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

IF ISNULL(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'ALTER ANY SECURITY POLICY'), 0) <> 1
    THROW 51050, N'Firma satir guvenligi kurulumu icin ALTER ANY SECURITY POLICY yetkisi gerekir.', 1;

BEGIN TRANSACTION;

DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = N'Exclusive',
    @LockOwner = N'Transaction', @LockTimeout = 15000;
IF @lockResult < 0
    THROW 51052, N'Sema yukseltme kilidi alinamadi. Degisiklik uygulanmadi.', 1;

IF OBJECT_ID(N'dbo.fn_TenantAccess', N'IF') IS NULL
    EXEC(N'CREATE FUNCTION dbo.fn_TenantAccess (@TenantId uniqueidentifier)
        RETURNS TABLE WITH SCHEMABINDING AS RETURN
        SELECT 1 AS Allowed
        WHERE @TenantId = CAST(SESSION_CONTEXT(N''TenantId'') AS uniqueidentifier)
           OR CAST(SESSION_CONTEXT(N''SystemContext'') AS bit) = 1;');

IF NOT EXISTS (SELECT 1 FROM sys.security_policies WHERE schema_id = SCHEMA_ID(N'dbo') AND name = N'TenantIsolation')
    EXEC(N'CREATE SECURITY POLICY dbo.TenantIsolation
    ADD FILTER PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.Invoices,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.Invoices AFTER INSERT,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.Invoices AFTER UPDATE,
    ADD FILTER PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.InvoiceStatusHistory,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.InvoiceStatusHistory AFTER INSERT,
    ADD FILTER PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.InvoiceActions,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.InvoiceActions AFTER INSERT,
    ADD FILTER PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.AuditEvents,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.AuditEvents AFTER INSERT,
    ADD FILTER PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.IncomingInvoices,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.IncomingInvoices AFTER INSERT,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.IncomingInvoices AFTER UPDATE,
    ADD FILTER PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.DocumentSequences,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.DocumentSequences AFTER INSERT,
    ADD FILTER PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.Customers,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.Customers AFTER INSERT,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.Customers AFTER UPDATE,
    ADD FILTER PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.Products,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.Products AFTER INSERT,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.Products AFTER UPDATE,
    ADD FILTER PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.TenantSettings,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.TenantSettings AFTER INSERT,
    ADD BLOCK PREDICATE  dbo.fn_TenantAccess(TenantId) ON dbo.TenantSettings AFTER UPDATE
    WITH (STATE = ON, SCHEMABINDING = ON);');

COMMIT TRANSACTION;
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 1)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (1, N'GIB Framework ilk kurulum');
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Announcements WHERE Id = '6f0c2a1e-3d4b-4c5a-9e8f-1a2b3c4d5e01')
    INSERT dbo.Announcements (Id, Title, Message, Level, Audience, TenantId, StartsAt, EndsAt, IsActive, CreatedBy, CreatedAt, UpdatedAt)
    VALUES (
        '6f0c2a1e-3d4b-4c5a-9e8f-1a2b3c4d5e01',
        N'GIB Framework''e hoş geldiniz',
        N'e-Fatura ve e-Arşiv faturalarınızı tek ekrandan oluşturabilir, onaylayabilir, imzalayabilir ve takip edebilirsiniz.',
        'Info',
        'Everyone',
        NULL,
        SYSDATETIMEOFFSET(),
        NULL,
        1,
        N'system',
        SYSDATETIMEOFFSET(),
        SYSDATETIMEOFFSET());
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 2)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (2, N'Cari kartlar, ürünler, firma ayarları, API anahtarları, il/ilçe/mahalle, taslak numarası');
GO

MERGE dbo.Provinces AS t
USING (VALUES
    (23, 1, N'Adana'),
    (24, 2, N'Adıyaman'),
    (25, 3, N'Afyonkarahisar'),
    (26, 4, N'Ağrı'),
    (27, 5, N'Amasya'),
    (28, 6, N'Ankara'),
    (29, 7, N'Antalya'),
    (30, 8, N'Artvin'),
    (31, 9, N'Aydın'),
    (32, 10, N'Balıkesir'),
    (33, 11, N'Bilecik'),
    (34, 12, N'Bingöl'),
    (35, 13, N'Bitlis'),
    (36, 14, N'Bolu'),
    (37, 15, N'Burdur'),
    (38, 16, N'Bursa'),
    (39, 17, N'Çanakkale'),
    (40, 18, N'Çankırı'),
    (41, 19, N'Çorum'),
    (42, 20, N'Denizli'),
    (43, 21, N'Diyarbakır'),
    (44, 22, N'Edirne'),
    (45, 23, N'Elazığ'),
    (46, 24, N'Erzincan'),
    (47, 25, N'Erzurum'),
    (48, 26, N'Eskişehir'),
    (49, 27, N'Gaziantep'),
    (50, 28, N'Giresun'),
    (51, 29, N'Gümüşhane'),
    (52, 30, N'Hakkari'),
    (53, 31, N'Hatay'),
    (54, 32, N'Isparta'),
    (55, 33, N'Mersin'),
    (56, 34, N'İstanbul'),
    (57, 35, N'İzmir'),
    (58, 36, N'Kars'),
    (59, 37, N'Kastamonu'),
    (60, 38, N'Kayseri'),
    (61, 39, N'Kırklareli'),
    (62, 40, N'Kırşehir'),
    (63, 41, N'Kocaeli'),
    (64, 42, N'Konya'),
    (65, 43, N'Kütahya'),
    (66, 44, N'Malatya'),
    (67, 45, N'Manisa'),
    (68, 46, N'Kahramanmaraş'),
    (69, 47, N'Mardin'),
    (70, 48, N'Muğla'),
    (71, 49, N'Muş'),
    (72, 50, N'Nevşehir'),
    (73, 51, N'Niğde'),
    (74, 52, N'Ordu'),
    (75, 53, N'Rize'),
    (76, 54, N'Sakarya'),
    (77, 55, N'Samsun'),
    (78, 56, N'Siirt'),
    (79, 57, N'Sinop'),
    (80, 58, N'Sivas'),
    (81, 59, N'Tekirdağ'),
    (82, 60, N'Tokat'),
    (83, 61, N'Trabzon'),
    (84, 62, N'Tunceli'),
    (85, 63, N'Şanlıurfa'),
    (86, 64, N'Uşak'),
    (87, 65, N'Van'),
    (88, 66, N'Yozgat'),
    (89, 67, N'Zonguldak'),
    (90, 68, N'Aksaray'),
    (91, 69, N'Bayburt'),
    (92, 70, N'Karaman'),
    (93, 71, N'Kırıkkale'),
    (94, 72, N'Batman'),
    (95, 73, N'Şırnak'),
    (96, 74, N'Bartın'),
    (97, 75, N'Ardahan'),
    (98, 76, N'Iğdır'),
    (99, 77, N'Yalova'),
    (100, 78, N'Karabük'),
    (101, 79, N'Kilis'),
    (102, 80, N'Osmaniye'),
    (103, 81, N'Düzce')
) AS s (Id, PlateCode, Name)
ON t.Id = s.Id
WHEN MATCHED AND (t.Name <> s.Name OR t.PlateCode <> s.PlateCode) THEN UPDATE SET Name = s.Name, PlateCode = s.PlateCode
WHEN NOT MATCHED THEN INSERT (Id, PlateCode, Name) VALUES (s.Id, s.PlateCode, s.Name);
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Announcements WHERE Id = '6f0c2a1e-3d4b-4c5a-9e8f-1a2b3c4d5e02')
    INSERT dbo.Announcements (Id, Title, Message, Level, Audience, TenantId, StartsAt, EndsAt, IsActive, CreatedBy, CreatedAt, UpdatedAt)
    VALUES (
        '6f0c2a1e-3d4b-4c5a-9e8f-1a2b3c4d5e02',
        N'UYARI',
        N'UYARI: BU PAKET VERGİYE TABİ OLAN MALİ VERİ OLUŞTURUR. BU PAKET NEDENİYLE OLUŞABİLECEK SORUNLARDAN BU PAKET SORUMLU TUTULAMAZ, RİSK KULLANANA AİTTİR. RİSKLİ GÖRÜYORSANIZ KULLANMAYINIZ.',
        'Danger',
        'Everyone',
        NULL,
        '2026-01-01T00:00:00+03:00',
        NULL,
        1,
        N'system',
        SYSDATETIMEOFFSET(),
        SYSDATETIMEOFFSET());
GO

EXEC sp_set_session_context @key = N'SystemContext', @value = 1;

;WITH pending AS (
    SELECT i.Id, i.TenantId, YEAR(i.IssueDate) AS FiscalYear,
           ROW_NUMBER() OVER (PARTITION BY i.TenantId, YEAR(i.IssueDate) ORDER BY i.CreatedAt, i.ClusterKey)
             + ISNULL(s.LastValue, 0) AS Seq
      FROM dbo.Invoices i
      LEFT JOIN dbo.DocumentSequences s
        ON s.TenantId = i.TenantId AND s.DocumentKind = 'Draft' AND s.Prefix = 'TSL' AND s.FiscalYear = YEAR(i.IssueDate)
     WHERE i.DraftNumber IS NULL
)
UPDATE i
   SET DraftNumber = 'TSL' + CAST(p.FiscalYear AS char(4)) + RIGHT('000000000' + CAST(p.Seq AS varchar(9)), 9)
  FROM dbo.Invoices i
  JOIN pending p ON p.Id = i.Id;

MERGE dbo.DocumentSequences AS t
USING (
    SELECT TenantId, YEAR(IssueDate) AS FiscalYear, MAX(CAST(RIGHT(DraftNumber, 9) AS bigint)) AS LastValue
      FROM dbo.Invoices
     WHERE DraftNumber IS NOT NULL
     GROUP BY TenantId, YEAR(IssueDate)
) AS s
ON t.TenantId = s.TenantId AND t.DocumentKind = 'Draft' AND t.Prefix = 'TSL' AND t.FiscalYear = s.FiscalYear
WHEN MATCHED AND t.LastValue < s.LastValue THEN UPDATE SET LastValue = s.LastValue, UpdatedAt = SYSDATETIMEOFFSET()
WHEN NOT MATCHED THEN INSERT (TenantId, DocumentKind, Prefix, FiscalYear, LastValue, UpdatedAt)
                      VALUES (s.TenantId, 'Draft', 'TSL', s.FiscalYear, s.LastValue, SYSDATETIMEOFFSET());

EXEC sp_set_session_context @key = N'SystemContext', @value = 0;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 3)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (3, N'Şifre sıfırlama talepleri, rol hiyerarşisi');
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 4)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (4, N'Firma logosu, e-posta / SMS kuyruğu, olay kuyruğu, üçüncü taraf entegrasyonlar, kullanıcı telefonu');
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.TaxOffices)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.TaxOfficeSnapshots WHERE Id = '01a118c9-29aa-7ef2-9f05-783f5dc8df13')
        INSERT dbo.TaxOfficeSnapshots (Id, SourceType, SourceUrl, PublishedAt, DownloadedAt, Sha256, ParserVersion, RecordCount, PreviousSnapshotId,
                                       ImportedBy, ValidationStatus, ValidationErrorsJson, RecordsJson, DiffJson, ApprovedBy, ApprovedAt, EffectiveFrom)
        VALUES ('01a118c9-29aa-7ef2-9f05-783f5dc8df13', N'GIB_PDF', N'https://cdn.gib.gov.tr/api/gibportal-file/file/getFileResources?objectKey=arsiv%2Fyardim-kaynaklar%2Fyararli-bilgiler%2FDefterdarlıkveVergiDaireleriListesi.pdf', NULL, '2026-10-07T23:53:19.0181278+00:00', '793e8866543811f5f8ab7982a3d322dece4406a3f01437f59cff56330720408b', N'gib-vd-pdf-2026.06', 860, NULL,
                N'sistem:gib-aktarim', 'Approved', N'[]', N'[]', N'{"changes":[]}', N'sistem:onay', '2026-10-07T23:53:19.5086466+00:00', '2026-10-08');

    INSERT dbo.TaxOffices (Id, GibCode, Name, NormalizedName, SearchKey, OfficeType, ProvinceCode, ProvinceName, DistrictName, ParentGibCode, IsBranch, EffectiveFrom, EffectiveTo, SourceSnapshotId)
    VALUES
        ('01a118c9-2b9f-7250-8538-94afd1900c9a', N'01201', N'Ceyhan Vergi Dairesi Müdürlüğü', N'CEYHAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CEYHAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'Ceyhan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-78b8-8a6a-a4d22a641789', N'01203', N'Kozan Vergi Dairesi Müdürlüğü', N'KOZAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOZAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'Kozan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-72d7-ba6e-410f30060db8', N'01205', N'Karataş Vergi Dairesi Müdürlüğü', N'KARATAŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARATAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'Karataş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7e21-bcf5-d452c32aa278', N'01250', N'Adana İhtisas Vergi Dairesi Müdürlüğü', N'ADANA İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ADANA IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-794b-bb9b-cd359a6610e1', N'01251', N'5 Ocak Vergi Dairesi Müdürlüğü', N'5 OCAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'5 OCAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-75ec-ae87-63e207aa9019', N'01252', N'Yüreğir Vergi Dairesi Müdürlüğü', N'YÜREĞİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YUREGIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7ef7-805c-023f5374eb3c', N'01253', N'Seyhan Vergi Dairesi Müdürlüğü', N'SEYHAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEYHAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-74c9-a975-ba8bba77ded4', N'01254', N'Ziyapaşa Vergi Dairesi Müdürlüğü', N'ZİYAPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ZIYAPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7c1e-82f7-4b43ab520bb6', N'01255', N'Çukurova Vergi Dairesi Müdürlüğü', N'ÇUKUROVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CUKUROVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7156-93c1-7a7bcf8a79fd', N'01256', N'Pozantı Vergi Dairesi Müdürlüğü', N'POZANTI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'POZANTI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'Pozantı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7fbe-986b-0ceabcd53f70', N'01257', N'İmamoğlu Vergi Dairesi Müdürlüğü', N'İMAMOĞLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IMAMOGLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'İmamoğlu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7afc-bd39-0e38e9343cfb', N'01258', N'Karaisalı Vergi Dairesi Müdürlüğü', N'KARAİSALI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARAISALI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'Karaisalı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-77cb-acbb-dd57015512be', N'01259', N'Yumurtalık Vergi Dairesi Müdürlüğü', N'YUMURTALIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YUMURTALIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'Yumurtalık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-72f7-88ce-257a1ca7410d', N'01260', N'Tufanbeyli Vergi Dairesi Müdürlüğü', N'TUFANBEYLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TUFANBEYLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'Tufanbeyli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-78c6-a7a3-484757a49ee8', N'01261', N'Feke Vergi Dairesi Müdürlüğü', N'FEKE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'FEKE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'Feke', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7bb5-b12a-3502435739c9', N'01262', N'Saimbeyli Vergi Dairesi Müdürlüğü', N'SAİMBEYLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SAIMBEYLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'Saimbeyli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7651-8dc5-05c4ae9c8364', N'01263', N'Aladağ Vergi Dairesi Müdürlüğü', N'ALADAĞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALADAG VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'01', N'Adana', N'Aladağ', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7cf4-a04d-81802c7ac6cc', N'02260', N'Adıyaman Vergi Dairesi Müdürlüğü', N'ADIYAMAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ADIYAMAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'02', N'Adıyaman', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7283-91dc-96b00c54bd71', N'02261', N'Kahta Vergi Dairesi Müdürlüğü', N'KAHTA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAHTA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'02', N'Adıyaman', N'Kahta', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-710d-92c7-a5dac0872d9f', N'02262', N'Besni Vergi Dairesi Müdürlüğü', N'BESNİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BESNI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'02', N'Adıyaman', N'Besni', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7a14-b5d1-33d4d5784dc0', N'02263', N'Gölbaşı Vergi Dairesi Müdürlüğü', N'GÖLBAŞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOLBASI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'02', N'Adıyaman', N'Gölbaşı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-71ee-ab0a-d6bd68cae1f1', N'02264', N'Çelikhan Vergi Dairesi Müdürlüğü', N'ÇELİKHAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CELIKHAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'02', N'Adıyaman', N'Çelikhan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-76ad-924e-8b117c317fc3', N'02265', N'Sincik Vergi Dairesi Müdürlüğü', N'SİNCİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SINCIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'02', N'Adıyaman', N'Sincik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7a8a-b792-b6ed7218e588', N'02266', N'Karakuş Vergi Dairesi Müdürlüğü', N'KARAKUŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARAKUS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'02', N'Adıyaman', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7aae-80c7-e0c81cbbe3da', N'03201', N'Tınaztepe Vergi Dairesi Müdürlüğü', N'TINAZTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TINAZTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-783f-8c11-8c69ce12afc4', N'03202', N'Çay Vergi Dairesi Müdürlüğü', N'ÇAY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Çay', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7144-97bf-89f68f444d79', N'03260', N'Dinar Vergi Dairesi Müdürlüğü', N'DİNAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Dinar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7901-abb3-5eafe890e877', N'03261', N'Bolvadin Vergi Dairesi Müdürlüğü', N'BOLVADİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOLVADIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Bolvadin', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7c41-a915-ae799a4db5b4', N'03262', N'Emirdağ Vergi Dairesi Müdürlüğü', N'EMİRDAĞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EMIRDAG VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Emirdağ', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7989-ab87-38d33d403e29', N'03263', N'Sandıklı Vergi Dairesi Müdürlüğü', N'SANDIKLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SANDIKLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Sandıklı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7864-ac57-91f17488e93e', N'03264', N'İscehisar Vergi Dairesi Müdürlüğü', N'İSCEHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ISCEHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'İscehisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-71bd-ae4d-69483504865f', N'03265', N'Sinanpaşa Vergi Dairesi Müdürlüğü', N'SİNANPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SINANPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Sinanpaşa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-749d-89df-69357aaab700', N'03266', N'Şuhut Vergi Dairesi Müdürlüğü', N'ŞUHUT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SUHUT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Şuhut', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-70ee-8024-ed25c0b079d7', N'03267', N'İhsaniye Vergi Dairesi Müdürlüğü', N'İHSANİYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IHSANIYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'İhsaniye', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7a33-858a-5911268fbae1', N'03268', N'Sultandağı Vergi Dairesi Müdürlüğü', N'SULTANDAĞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SULTANDAGI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Sultandağı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-75db-a401-5c498c1ea2f7', N'03269', N'Çobanlar Vergi Dairesi Müdürlüğü', N'ÇOBANLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'COBANLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Çobanlar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-744f-be65-3fdecacca425', N'03270', N'Dazkırı Vergi Dairesi Müdürlüğü', N'DAZKIRI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DAZKIRI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Dazkırı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7352-8ac8-7c8d718eadd8', N'03271', N'Başmakçı Vergi Dairesi Müdürlüğü', N'BAŞMAKÇI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BASMAKCI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Başmakçı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7399-812a-88612d9ef717', N'03272', N'Evciler Vergi Dairesi Müdürlüğü', N'EVCİLER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EVCILER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', N'Evciler', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7686-8e3f-d2a2e3a3f881', N'03273', N'Çiğiltepe Vergi Dairesi Müdürlüğü', N'ÇİĞİLTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CIGILTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7559-81f1-98ae932bbd78', N'03280', N'Kocatepe Vergi Dairesi Müdürlüğü', N'KOCATEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOCATEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'03', N'Afyonkarahisar', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7753-b905-41bbcc11e418', N'04260', N'Ağrı Vergi Dairesi Müdürlüğü', N'AĞRI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AGRI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'04', N'Ağrı', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-787d-8d1a-f94da7fcd273', N'04261', N'Doğubeyazıt Vergi Dairesi Müdürlüğü', N'DOĞUBEYAZIT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DOGUBEYAZIT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'04', N'Ağrı', N'Doğubeyazıt', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7107-9759-25b31c44e0ec', N'04262', N'Patnos Vergi Dairesi Müdürlüğü', N'PATNOS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PATNOS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'04', N'Ağrı', N'Patnos', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-773a-88ad-c9d13a653299', N'04263', N'Diyadin Vergi Dairesi Müdürlüğü', N'DİYADİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DIYADIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'04', N'Ağrı', N'Diyadin', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7199-8018-9776e684fdee', N'04264', N'Eleşkirt Vergi Dairesi Müdürlüğü', N'ELEŞKİRT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ELESKIRT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'04', N'Ağrı', N'Eleşkirt', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-73ff-9aeb-302cb4ac5633', N'04265', N'Tutak Vergi Dairesi Müdürlüğü', N'TUTAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TUTAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'04', N'Ağrı', N'Tutak', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7969-9eb0-ca67f89656e2', N'04266', N'İshakpaşa Vergi Dairesi Müdürlüğü', N'İSHAKPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ISHAKPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'04', N'Ağrı', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7ac7-b445-b2b64f7ce2d2', N'05260', N'Amasya Vergi Dairesi Müdürlüğü', N'AMASYA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AMASYA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'05', N'Amasya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-70e8-b7bd-cecf4a872a0e', N'05261', N'Merzifon Vergi Dairesi Müdürlüğü', N'MERZİFON VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MERZIFON VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'05', N'Amasya', N'Merzifon', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7bfb-99d9-a73526df85ea', N'05262', N'Gümüşhacıköy Vergi Dairesi Müdürlüğü', N'GÜMÜŞHACIKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GUMUSHACIKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'05', N'Amasya', N'Gümüşhacıköy', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-763b-8a53-457db505edaf', N'05263', N'Taşova Vergi Dairesi Müdürlüğü', N'TAŞOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TASOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'05', N'Amasya', N'Taşova', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7f4d-9812-d77017d6698f', N'05264', N'Suluova Vergi Dairesi Müdürlüğü', N'SULUOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SULUOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'05', N'Amasya', N'Suluova', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7771-ae39-28e7ec733901', N'05265', N'Göynücek Vergi Dairesi Müdürlüğü', N'GÖYNÜCEK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOYNUCEK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'05', N'Amasya', N'Göynücek', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-78de-a35e-c2808c634a84', N'06205', N'Polatlı Vergi Dairesi Müdürlüğü', N'POLATLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'POLATLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Polatlı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7cdf-bdb0-4549d4f80f9c', N'06207', N'Şereflikoçhisar Vergi Dairesi Müdürlüğü', N'ŞEREFLİKOÇHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEREFLIKOCHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Şereflikoçhisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7762-8ed5-8abcfa9c909b', N'06209', N'Beypazarı Vergi Dairesi Müdürlüğü', N'BEYPAZARI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BEYPAZARI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Beypazarı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7128-8499-1f63bfd622bd', N'06211', N'Çubuk Vergi Dairesi Müdürlüğü', N'ÇUBUK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CUBUK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Çubuk', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-767e-812c-fec3dc223de3', N'06213', N'Haymana Vergi Dairesi Müdürlüğü', N'HAYMANA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HAYMANA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Haymana', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-71c2-8203-c55c4c49c8b0', N'06215', N'Elmadağ Vergi Dairesi Müdürlüğü', N'ELMADAĞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ELMADAG VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Elmadağ', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7f5f-83bd-1cc9a6422971', N'06252', N'Veraset ve İntikal Vergi Dairesi Müdürlüğü', N'VERASET VE İNTİKAL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'VERASET VE INTIKAL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-75cd-a9a3-856ad6717b43', N'06253', N'Kavaklıdere Vergi Dairesi Müdürlüğü', N'KAVAKLIDERE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAVAKLIDERE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7895-90e5-92cf1032c161', N'06254', N'Maltepe Vergi Dairesi Müdürlüğü', N'MALTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MALTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-72d7-80d7-e897e3c21579', N'06255', N'Yenimahalle Vergi Dairesi Müdürlüğü', N'YENİMAHALLE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YENIMAHALLE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba0-7c4b-abfb-5e3b1c19038d', N'06257', N'Çankaya Vergi Dairesi Müdürlüğü', N'ÇANKAYA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CANKAYA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-796e-be1c-48ca6943595e', N'06258', N'Kızılbey Vergi Dairesi Müdürlüğü', N'KIZILBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIZILBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-73e7-bb31-a77963aff06c', N'06259', N'Mithatpaşa Vergi Dairesi Müdürlüğü', N'MİTHATPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MITHATPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-76af-9e9e-06c4a2f58130', N'06260', N'Ulus Vergi Dairesi Müdürlüğü', N'ULUS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ULUS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-79f1-8414-a3f2959db3c9', N'06261', N'Yıldırım Beyazıt Vergi Dairesi Müdürlüğü', N'YILDIRIM BEYAZIT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YILDIRIM BEYAZIT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-72be-922d-57e7f180070e', N'06262', N'Seğmenler Vergi Dairesi Müdürlüğü', N'SEĞMENLER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEGMENLER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-74cd-8772-0de3865807e8', N'06264', N'Dikimevi Vergi Dairesi Müdürlüğü', N'DİKİMEVİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DIKIMEVI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-752f-8d3a-7ae19f601297', N'06265', N'Doğanbey Vergi Dairesi Müdürlüğü', N'DOĞANBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DOGANBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7030-b3b1-70bb9cf8b9a6', N'06266', N'Yeğenbey Vergi Dairesi Müdürlüğü', N'YEĞENBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YEGENBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-771c-87b4-6dc845772515', N'06268', N'Hitit Vergi Dairesi Müdürlüğü', N'HİTİT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HITIT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7eac-bb48-5de34e1c0ed0', N'06269', N'Yahya Galip Vergi Dairesi Müdürlüğü', N'YAHYA GALİP VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YAHYA GALIP VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-79b7-92de-35631cb23956', N'06270', N'Muhammet Karagüzel Vergi Dairesi Müdürlüğü', N'MUHAMMET KARAGÜZEL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MUHAMMET KARAGUZEL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-74e5-b284-7efd298c60fb', N'06271', N'Ostim Vergi Dairesi Müdürlüğü', N'OSTİM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'OSTIM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-79bf-a28e-f2855121a847', N'06272', N'Gölbaşı Vergi Dairesi Müdürlüğü', N'GÖLBAŞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOLBASI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-753f-8d51-e65192bb571b', N'06273', N'Sincan Vergi Dairesi Müdürlüğü', N'SİNCAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SINCAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7501-a75b-d5e6e57dab5b', N'06274', N'Dışkapı Vergi Dairesi Müdürlüğü', N'DIŞKAPI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DISKAPI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7724-8609-9f99f9e79617', N'06275', N'Etimesgut Vergi Dairesi Müdürlüğü', N'ETİMESGUT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ETIMESGUT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7d93-9f07-bb2ee39b1ce7', N'06276', N'Başkent Vergi Dairesi Müdürlüğü', N'BAŞKENT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BASKENT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7e4a-8780-4446a80d7d6a', N'06277', N'Cumhuriyet Vergi Dairesi Müdürlüğü', N'CUMHURİYET VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CUMHURIYET VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7307-9f42-3c9767801717', N'06278', N'Keçiören Vergi Dairesi Müdürlüğü', N'KEÇİÖREN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KECIOREN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-756a-8413-be69a3ce5e1a', N'06279', N'Kahramankazan Vergi Dairesi Müdürlüğü', N'KAHRAMANKAZAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAHRAMANKAZAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Kahramankazan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7c33-aa3f-e01daf3cf55d', N'06280', N'Anadolu İhtisas Vergi Dairesi Müdürlüğü', N'ANADOLU İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ANADOLU IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7c5b-85d6-f173a975fb1c', N'06281', N'Ankara İhtisas Vergi Dairesi Müdürlüğü', N'ANKARA İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ANKARA IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7039-877c-c22cd19f1866', N'06282', N'Harçlar Vergi Dairesi Müdürlüğü', N'HARÇLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HARCLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-72a1-aab3-73bce815674b', N'06283', N'Ankara Kurumlar Vergi Dairesi Müdürlüğü', N'ANKARA KURUMLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ANKARA KURUMLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7a9e-8d48-d611a9175ea1', N'06284', N'İvedik Vergi Dairesi Müdürlüğü', N'İVEDİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IVEDIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7cac-875f-f853d65ae70a', N'06285', N'100. Yıl İhtisas Vergi Dairesi Müdürlüğü', N'100. YIL İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'100. YIL IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-77a7-8ac8-4ff12195a6ec', N'06286', N'Akyurt Vergi Dairesi Müdürlüğü', N'AKYURT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKYURT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Akyurt', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7e23-920e-ecfab6de3591', N'06287', N'Kızılcahamam Vergi Dairesi Müdürlüğü', N'KIZILCAHAMAM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIZILCAHAMAM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Kızılcahamam', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-78a5-ae5d-88a4a536622d', N'06288', N'Nallıhan Vergi Dairesi Müdürlüğü', N'NALLIHAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NALLIHAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Nallıhan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-76ae-8a03-f3a86860e7e1', N'06289', N'Ayaş Vergi Dairesi Müdürlüğü', N'AYAŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AYAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Ayaş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7d87-a53f-09dd357f79e3', N'06290', N'Bala Vergi Dairesi Müdürlüğü', N'BALA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BALA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Balâ', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7787-a91d-22f684ea87e1', N'06291', N'Kalecik Vergi Dairesi Müdürlüğü', N'KALECİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KALECIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', N'Kalecik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7c00-b3d1-2b8c60461ac7', N'06292', N'Beytepe Vergi Dairesi Müdürlüğü', N'BEYTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BEYTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'06', N'Ankara', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7019-9d89-2e24039f20bf', N'07201', N'Alanya Vergi Dairesi Müdürlüğü', N'ALANYA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALANYA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Alanya', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-74c7-9a79-f88d131032e4', N'07202', N'Serik Vergi Dairesi Müdürlüğü', N'SERİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SERIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Serik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7aa4-a7c3-98cfee8ffd1a', N'07203', N'Manavgat Vergi Dairesi Müdürlüğü', N'MANAVGAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MANAVGAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Manavgat', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7c0f-89a2-3f06a70c5994', N'07204', N'Elmalı Vergi Dairesi Müdürlüğü', N'ELMALI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ELMALI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Elmalı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-71f6-8102-8a82939b6dca', N'07205', N'Kemer Vergi Dairesi Müdürlüğü', N'KEMER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KEMER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Kemer', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7f6f-a27a-0886bd597bfc', N'07206', N'Kumluca Vergi Dairesi Müdürlüğü', N'KUMLUCA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KUMLUCA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Kumluca', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7269-895d-334f0757d7e3', N'07251', N'Üçkapılar Vergi Dairesi Müdürlüğü', N'ÜÇKAPILAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'UCKAPILAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7637-83b2-3ceaed56e260', N'07252', N'Kalekapı Vergi Dairesi Müdürlüğü', N'KALEKAPI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KALEKAPI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-750b-9062-4baabbb85a7a', N'07253', N'Muratpaşa Vergi Dairesi Müdürlüğü', N'MURATPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MURATPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-77af-bee1-2d4dda00803e', N'07254', N'Düden Vergi Dairesi Müdürlüğü', N'DÜDEN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DUDEN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-73f5-a389-8c1a003bc27c', N'07255', N'Antalya Kurumlar Vergi Dairesi Müdürlüğü', N'ANTALYA KURUMLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ANTALYA KURUMLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7172-a59a-0c51c63328af', N'07256', N'Antalya İhtisas Vergi Dairesi Müdürlüğü', N'ANTALYA İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ANTALYA IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7dd7-a961-8e725cae6036', N'07257', N'Korkuteli Vergi Dairesi Müdürlüğü', N'KORKUTELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KORKUTELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Korkuteli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7868-b2e0-9cd18fb8b3c7', N'07258', N'Kaş Vergi Dairesi Müdürlüğü', N'KAŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Kaş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-70b0-8399-2373640d9e0a', N'07259', N'Finike Vergi Dairesi Müdürlüğü', N'FİNİKE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'FINIKE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Finike', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7dc8-81ac-138a8f5bd987', N'07260', N'Gazipaşa Vergi Dairesi Müdürlüğü', N'GAZİPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GAZIPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Gazipaşa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-74bf-a098-a50e93096316', N'07261', N'Demre Vergi Dairesi Müdürlüğü', N'DEMRE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DEMRE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Demre', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-788c-807b-4a33b1f93d84', N'07262', N'Akseki Vergi Dairesi Müdürlüğü', N'AKSEKİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKSEKI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', N'Akseki', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7eaa-b18f-63c40646b7a2', N'07263', N'Falez Vergi Dairesi Müdürlüğü', N'FALEZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'FALEZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'07', N'Antalya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-76bc-a2c0-b1fa3c5cb773', N'08260', N'Artvin Vergi Dairesi Müdürlüğü', N'ARTVİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARTVIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'08', N'Artvin', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7fe2-bb77-46492853e4b1', N'08261', N'Hopa Vergi Dairesi Müdürlüğü', N'HOPA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HOPA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'08', N'Artvin', N'Hopa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7f6d-ab91-7cf2d07cb6d5', N'08262', N'Arhavi Vergi Dairesi Müdürlüğü', N'ARHAVİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARHAVI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'08', N'Artvin', N'Arhavi', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7bbc-b08e-8d5e5b5c324e', N'08263', N'Borçka Vergi Dairesi Müdürlüğü', N'BORÇKA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BORCKA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'08', N'Artvin', N'Borçka', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-7103-8a23-10bc9f3e3a1d', N'08264', N'Yusufeli Vergi Dairesi Müdürlüğü', N'YUSUFELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YUSUFELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'08', N'Artvin', N'Yusufeli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-79a9-85e0-ba97d2e28993', N'08265', N'Şavşat Vergi Dairesi Müdürlüğü', N'ŞAVŞAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SAVSAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'08', N'Artvin', N'Şavşat', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba1-722b-8f8a-23ad4f09d57c', N'08266', N'Ardanuç Vergi Dairesi Müdürlüğü', N'ARDANUÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARDANUC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'08', N'Artvin', N'Ardanuç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7f1c-b8c2-85d5ab07851e', N'09201', N'Efeler Vergi Dairesi Müdürlüğü', N'EFELER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EFELER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7d40-b8ab-d89ef10afae5', N'09260', N'Nazilli Vergi Dairesi Müdürlüğü', N'NAZİLLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NAZILLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Nazilli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-785f-beae-b066cc346a8d', N'09261', N'Söke Vergi Dairesi Müdürlüğü', N'SÖKE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SOKE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Söke', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7254-b31c-edbc11baa2c6', N'09262', N'Çine Vergi Dairesi Müdürlüğü', N'ÇİNE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CINE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Çine', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7c35-b09f-ec95d93e4dec', N'09263', N'Germencik Vergi Dairesi Müdürlüğü', N'GERMENCİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GERMENCIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Germencik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-70e6-a8c6-3c3041d5b42e', N'09265', N'Kuşadası Vergi Dairesi Müdürlüğü', N'KUŞADASI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KUSADASI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Kuşadası', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-75cd-9877-98b20e3e3d76', N'09280', N'Güzelhisar Vergi Dairesi Müdürlüğü', N'GÜZELHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GUZELHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7bec-a9e9-4dbc354eb0db', N'09281', N'Didim Vergi Dairesi Müdürlüğü', N'DİDİM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DIDIM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Didim', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7cff-a8a7-e180a1cbd761', N'09282', N'İncirliova Vergi Dairesi Müdürlüğü', N'İNCİRLİOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'INCIRLIOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'İncirliova', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-712a-a076-7e04f0c46fe4', N'09283', N'Kuyucak Vergi Dairesi Müdürlüğü', N'KUYUCAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KUYUCAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Kuyucak', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7152-b2f4-c5069b61dc61', N'09284', N'Bozdoğan Vergi Dairesi Müdürlüğü', N'BOZDOĞAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOZDOGAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Bozdoğan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-76c4-8f98-3898e70edbbe', N'09285', N'Sultanhisar Vergi Dairesi Müdürlüğü', N'SULTANHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SULTANHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Sultanhisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7af4-ad97-32f6f06ee577', N'09286', N'Karacasu Vergi Dairesi Müdürlüğü', N'KARACASU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARACASU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Karacasu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7f4f-8a1c-e69b93d2c2f7', N'09287', N'Koçarlı Vergi Dairesi Müdürlüğü', N'KOÇARLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOCARLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Koçarlı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7217-9b9e-b838489ad8e0', N'09288', N'Buharkent Vergi Dairesi Müdürlüğü', N'BUHARKENT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BUHARKENT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Buharkent', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-70d0-97ea-86f8e53b65fa', N'09289', N'Köşk Vergi Dairesi Müdürlüğü', N'KÖŞK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOSK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Köşk', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7c53-b2e5-5763bfe3f2c4', N'09290', N'Yenipazar Vergi Dairesi Müdürlüğü', N'YENİPAZAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YENIPAZAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Yenipazar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7ab9-ad73-77d55bcef9b1', N'09291', N'Karpuzlu Vergi Dairesi Müdürlüğü', N'KARPUZLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARPUZLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'09', N'Aydın', N'Karpuzlu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-729d-8869-f68cee3b770d', N'10201', N'Karesi Vergi Dairesi Müdürlüğü', N'KARESİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARESI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7e68-94d5-87a9044e328a', N'10260', N'Ayvalık Vergi Dairesi Müdürlüğü', N'AYVALIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AYVALIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Ayvalık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7577-8dc1-5655880bd96a', N'10261', N'Bandırma Vergi Dairesi Müdürlüğü', N'BANDIRMA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BANDIRMA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Bandırma', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7fad-ae15-ebd908564da9', N'10262', N'Burhaniye Vergi Dairesi Müdürlüğü', N'BURHANİYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BURHANIYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Burhaniye', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7073-9f02-d70fce1fef14', N'10263', N'Edremit Vergi Dairesi Müdürlüğü', N'EDREMİT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EDREMIT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Edremit', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-74cf-9084-d54e2b57e53b', N'10264', N'Gönen Vergi Dairesi Müdürlüğü', N'GÖNEN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GONEN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Gönen', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7cbd-b5c7-adb483af4b98', N'10265', N'Susurluk Vergi Dairesi Müdürlüğü', N'SUSURLUK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SUSURLUK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Susurluk', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-71fa-b53d-47df51a535b1', N'10266', N'Erdek Vergi Dairesi Müdürlüğü', N'ERDEK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERDEK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Erdek', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7855-98dd-10f4e5773675', N'10267', N'Bigadiç Vergi Dairesi Müdürlüğü', N'BİGADİÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BIGADIC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Bigadiç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7294-9aad-173f9b45f2f1', N'10268', N'Sındırgı Vergi Dairesi Müdürlüğü', N'SINDIRGI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SINDIRGI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Sındırgı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-730d-be59-1cca82e44e95', N'10269', N'Dursunbey Vergi Dairesi Müdürlüğü', N'DURSUNBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DURSUNBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Dursunbey', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-70b9-8b4d-1e556a54525f', N'10270', N'Gömeç Vergi Dairesi Müdürlüğü', N'GÖMEÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOMEC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Gömeç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7c9a-b687-2d3bf677bc4e', N'10271', N'Havran Vergi Dairesi Müdürlüğü', N'HAVRAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HAVRAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Havran', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7c3b-b4f6-919ec0d4d96c', N'10272', N'İvrindi Vergi Dairesi Müdürlüğü', N'İVRİNDİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IVRINDI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'İvrindi', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7bf9-bdd9-b2b56efb2c2e', N'10273', N'Manyas Vergi Dairesi Müdürlüğü', N'MANYAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MANYAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Manyas', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7cd7-8a51-b74111d71934', N'10274', N'Kepsut Vergi Dairesi Müdürlüğü', N'KEPSUT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KEPSUT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Kepsut', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-748b-a2cb-c18b14e17ac5', N'10275', N'Marmara Vergi Dairesi Müdürlüğü', N'MARMARA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MARMARA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Marmara', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-745a-87cf-e62f1a767c20', N'10276', N'Savaştepe Vergi Dairesi Müdürlüğü', N'SAVAŞTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SAVASTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', N'Savaştepe', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7357-8531-78aafda2b0e4', N'10277', N'Koca Seyit Vergi Dairesi Müdürlüğü', N'KOCA SEYİT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOCA SEYIT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-72a6-8f9d-c9d62c7b905e', N'10280', N'Kurtdereli Vergi Dairesi Müdürlüğü', N'KURTDERELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KURTDERELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'10', N'Balıkesir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7541-b31a-09c2b641bbe9', N'11260', N'Bilecik Vergi Dairesi Müdürlüğü', N'BİLECİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BILECIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'11', N'Bilecik', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-70a0-9f34-a92a479b783a', N'11261', N'Bozüyük Vergi Dairesi Müdürlüğü', N'BOZÜYÜK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOZUYUK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'11', N'Bilecik', N'Bozüyük', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7dba-a5d1-fa5ecc7c4eef', N'11262', N'Osmaneli Vergi Dairesi Müdürlüğü', N'OSMANELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'OSMANELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'11', N'Bilecik', N'Osmaneli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7513-a159-0bd9088aa60a', N'11263', N'Söğüt Vergi Dairesi Müdürlüğü', N'SÖĞÜT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SOGUT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'11', N'Bilecik', N'Söğüt', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-72bc-b7a7-6d211bc2f942', N'11264', N'Gölpazarı Vergi Dairesi Müdürlüğü', N'GÖLPAZARI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOLPAZARI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'11', N'Bilecik', N'Gölpazarı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7522-b796-ab0cffbc956a', N'11265', N'Kayı Vergi Dairesi Müdürlüğü', N'KAYI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAYI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'11', N'Bilecik', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7112-af4b-9cfdfd32e75d', N'12260', N'Bingöl Vergi Dairesi Müdürlüğü', N'BİNGÖL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BINGOL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'12', N'Bingöl', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-76a2-91bf-d3a323563fb1', N'12261', N'Solhan Vergi Dairesi Müdürlüğü', N'SOLHAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SOLHAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'12', N'Bingöl', N'Solhan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7ca7-9559-7671cbfb9dfb', N'12262', N'Genç Vergi Dairesi Müdürlüğü', N'GENÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GENC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'12', N'Bingöl', N'Genç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7680-919d-d783e07b0996', N'12263', N'Karlıova Vergi Dairesi Müdürlüğü', N'KARLIOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARLIOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'12', N'Bingöl', N'Karlıova', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-72fe-be6b-fba3c4d15334', N'12264', N'Yüzen Ada Vergi Dairesi Müdürlüğü', N'YÜZEN ADA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YUZEN ADA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'12', N'Bingöl', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7286-a743-bbcdcb532154', N'13260', N'Bitlis Vergi Dairesi Müdürlüğü', N'BİTLİS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BITLIS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'13', N'Bitlis', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7e28-b8b2-7853a8199c96', N'13261', N'Tatvan Vergi Dairesi Müdürlüğü', N'TATVAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TATVAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'13', N'Bitlis', N'Tatvan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7532-8d6f-43ecd27438e7', N'13262', N'Ahlat Vergi Dairesi Müdürlüğü', N'AHLAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AHLAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'13', N'Bitlis', N'Ahlat', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7d0a-a774-70dfe5cba73e', N'13263', N'Güroymak Vergi Dairesi Müdürlüğü', N'GÜROYMAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GUROYMAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'13', N'Bitlis', N'Göroymak', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-735d-8d0d-a8bed5f7061e', N'13264', N'Hizan Vergi Dairesi Müdürlüğü', N'HİZAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HIZAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'13', N'Bitlis', N'Hizan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-76d9-8580-1f1bf2d2b5f3', N'13265', N'Adilcevaz Vergi Dairesi Müdürlüğü', N'ADİLCEVAZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ADILCEVAZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'13', N'Bitlis', N'Adilcevaz', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7424-aa08-5a51052d540c', N'14260', N'Bolu Vergi Dairesi Müdürlüğü', N'BOLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'14', N'Bolu', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7a0e-84f0-399ab8abc964', N'14262', N'Gerede Vergi Dairesi Müdürlüğü', N'GEREDE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GEREDE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'14', N'Bolu', N'Gerede', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7f1a-a5a2-01168efa5161', N'14263', N'Göynük Vergi Dairesi Müdürlüğü', N'GÖYNÜK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOYNUK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'14', N'Bolu', N'Göynük', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-750b-a62a-7268f86aca66', N'14264', N'Mudurnu Vergi Dairesi Müdürlüğü', N'MUDURNU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MUDURNU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'14', N'Bolu', N'Mudurnu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba2-7efb-b134-8a9a630c238a', N'14265', N'Mengen Vergi Dairesi Müdürlüğü', N'MENGEN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MENGEN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'14', N'Bolu', N'Mengen', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-73c1-94b6-c5e113882f07', N'14266', N'Yeniçağa Vergi Dairesi Müdürlüğü', N'YENİÇAĞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YENICAGA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'14', N'Bolu', N'Yeniçağa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7c26-aa52-83e3e4d3d310', N'14267', N'Köroğlu Vergi Dairesi Müdürlüğü', N'KÖROĞLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOROGLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'14', N'Bolu', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-731e-b847-12a51fa73379', N'15260', N'Burdur Vergi Dairesi Müdürlüğü', N'BURDUR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BURDUR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'15', N'Burdur', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7314-84eb-d0b4b5d35c36', N'15261', N'Bucak Vergi Dairesi Müdürlüğü', N'BUCAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BUCAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'15', N'Burdur', N'Bucak', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7c7c-81ea-a591e86cb9ed', N'15262', N'Gölhisar Vergi Dairesi Müdürlüğü', N'GÖLHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOLHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'15', N'Burdur', N'Gölhisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7c2a-a353-6c3c45832153', N'15263', N'Çavdır Vergi Dairesi Müdürlüğü', N'ÇAVDIR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAVDIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'15', N'Burdur', N'Çavdır', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-78f2-a83a-84f38f506e80', N'15264', N'Yeşilova Vergi Dairesi Müdürlüğü', N'YEŞİLOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YESILOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'15', N'Burdur', N'Yeşilova', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-72f0-a450-978dbf9aac3d', N'15265', N'Tefenni Vergi Dairesi Müdürlüğü', N'TEFENNİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TEFENNI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'15', N'Burdur', N'Tefenni', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-70a4-bc33-29e9425c06c1', N'15266', N'Karamanlı Vergi Dairesi Müdürlüğü', N'KARAMANLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARAMANLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'15', N'Burdur', N'Karamanlı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7b4f-b5c5-f80a4bb21bfb', N'15267', N'Salda Vergi Dairesi Müdürlüğü', N'SALDA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SALDA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'15', N'Burdur', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-79f8-a7d2-b7e4b15925d6', N'16201', N'Gemlik Vergi Dairesi Müdürlüğü', N'GEMLİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GEMLIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', N'Gemlik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7263-9fab-92b351e08900', N'16202', N'İnegöl Vergi Dairesi Müdürlüğü', N'İNEGÖL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'INEGOL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', N'İnegöl', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-754a-8985-5e98e64f2e82', N'16203', N'Karacabey Vergi Dairesi Müdürlüğü', N'KARACABEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARACABEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', N'Karacabey', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7bca-b21a-6a51a3a907e2', N'16204', N'Mustafakemalpaşa Vergi Dairesi Müdürlüğü', N'MUSTAFAKEMALPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MUSTAFAKEMALPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', N'Mustafakemalpaşa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-730a-bc6d-e5b575831421', N'16205', N'Mudanya Vergi Dairesi Müdürlüğü', N'MUDANYA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MUDANYA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', N'Mudanya', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7380-8d54-d343d84fc60a', N'16206', N'Orhangazi Vergi Dairesi Müdürlüğü', N'ORHANGAZİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ORHANGAZI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', N'Orhangazi', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-77bd-8df9-9c4e8e1f4d82', N'16207', N'İznik Vergi Dairesi Müdürlüğü', N'İZNİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IZNIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', N'İznik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7942-ab81-7fd1baae8fb3', N'16208', N'Yenişehir Vergi Dairesi Müdürlüğü', N'YENİŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YENISEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', N'Yenişehir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7e23-945f-0d4049b23dc8', N'16250', N'Bursa İhtisas Vergi Dairesi Müdürlüğü', N'BURSA İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BURSA IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7c7f-866d-a28f328194d4', N'16251', N'Osmangazi Vergi Dairesi Müdürlüğü', N'OSMANGAZİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'OSMANGAZI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7bf2-9520-33db62c71837', N'16252', N'Yıldırım Vergi Dairesi Müdürlüğü', N'YILDIRIM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YILDIRIM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7c53-a61e-433690a38d3f', N'16253', N'Çekirge Vergi Dairesi Müdürlüğü', N'ÇEKİRGE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CEKIRGE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-77f7-9b73-20164cb09588', N'16254', N'Setbaşı Vergi Dairesi Müdürlüğü', N'SETBAŞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SETBASI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-714d-bb1f-528301930bbf', N'16255', N'Uludağ Vergi Dairesi Müdürlüğü', N'ULUDAĞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ULUDAG VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7b38-92fe-7027949b1b3c', N'16256', N'Yeşil Vergi Dairesi Müdürlüğü', N'YEŞİL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YESIL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7f9f-b61c-fea58fcd02de', N'16257', N'Nilüfer Vergi Dairesi Müdürlüğü', N'NİLÜFER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NILUFER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7875-886a-3ec3f106e684', N'16258', N'Ertuğrulgazi Vergi Dairesi Müdürlüğü', N'ERTUĞRULGAZİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERTUGRULGAZI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-794f-aeb4-75a9c75036df', N'16259', N'Gökdere Vergi Dairesi Müdürlüğü', N'GÖKDERE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOKDERE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-76b2-a0bb-eb9df3a94898', N'16260', N'Bursa Veraset ve Harçlar Vergi Dairesi Müdürlüğü', N'BURSA VERASET VE HARÇLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BURSA VERASET VE HARCLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7f00-a83b-9beca6825173', N'16261', N'Orhaneli Vergi Dairesi Müdürlüğü', N'ORHANELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ORHANELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', N'Orhaneli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7d01-a0ca-593cbdb7965c', N'16262', N'Kozahan Vergi Dairesi Müdürlüğü', N'KOZAHAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOZAHAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'16', N'Bursa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-74bd-83e9-5d8c15d3778a', N'17260', N'Çanakkale Vergi Dairesi Müdürlüğü', N'ÇANAKKALE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CANAKKALE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7637-8fdd-f461592eed39', N'17261', N'Biga Vergi Dairesi Müdürlüğü', N'BİGA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BIGA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Biga', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7af5-aecf-c8d6660f9efe', N'17262', N'Çan Vergi Dairesi Müdürlüğü', N'ÇAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Çan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7a6a-8852-3f85b3a6ac3e', N'17263', N'Gelibolu Vergi Dairesi Müdürlüğü', N'GELİBOLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GELIBOLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Gelibolu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7839-bce3-6c4ddc6b0772', N'17264', N'Ayvacık Vergi Dairesi Müdürlüğü', N'AYVACIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AYVACIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Ayvacık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7708-a00e-9ce11cb4df56', N'17265', N'Ezine Vergi Dairesi Müdürlüğü', N'EZİNE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EZINE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Ezine', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-71b1-ab03-7e99ea2206ad', N'17266', N'Lapseki Vergi Dairesi Müdürlüğü', N'LAPSEKİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'LAPSEKI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Lapseki', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-76b0-8fbe-3fc35c3b56c8', N'17267', N'Gökçeada Vergi Dairesi Müdürlüğü', N'GÖKÇEADA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOKCEADA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Gökçeada', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7fa9-98dc-ce37b5b368da', N'17268', N'Bayramiç Vergi Dairesi Müdürlüğü', N'BAYRAMİÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BAYRAMIC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Bayramiç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7e38-8da5-419c47ba1bc1', N'17269', N'Yenice Vergi Dairesi Müdürlüğü', N'YENİCE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YENICE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Yenice', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7534-bb64-daa54ac3fe23', N'17270', N'Eceabat Vergi Dairesi Müdürlüğü', N'ECEABAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ECEABAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Eceabat', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7e6b-ace8-8ac4e3737f19', N'17271', N'Bozcaada Vergi Dairesi Müdürlüğü', N'BOZCAADA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOZCAADA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'17', N'Çanakkale', N'Bozcaada', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7d94-9348-96a82601bb47', N'18260', N'Çankırı Vergi Dairesi Müdürlüğü', N'ÇANKIRI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CANKIRI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'18', N'Çankırı', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-779c-8177-308399d85836', N'18261', N'Çerkeş Vergi Dairesi Müdürlüğü', N'ÇERKEŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CERKES VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'18', N'Çankırı', N'Çerkeş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-73fa-a736-5c33b3f747f7', N'18262', N'Ilgaz Vergi Dairesi Müdürlüğü', N'ILGAZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ILGAZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'18', N'Çankırı', N'Ilgaz', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-72d1-892b-724e5a0f8ec8', N'18263', N'Orta Vergi Dairesi Müdürlüğü', N'ORTA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ORTA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'18', N'Çankırı', N'Orta', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7258-8a9a-27e807c6c7c1', N'18264', N'Şabanözü Vergi Dairesi Müdürlüğü', N'ŞABANÖZÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SABANOZU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'18', N'Çankırı', N'Şabanözü', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-76a8-a792-8066bfd73daf', N'18265', N'Karatekin Vergi Dairesi Müdürlüğü', N'KARATEKİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARATEKIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'18', N'Çankırı', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7a47-98ae-fccadb6ab62d', N'19260', N'Çorum Vergi Dairesi Müdürlüğü', N'ÇORUM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CORUM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'19', N'Çorum', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7dca-a102-733123de5a57', N'19261', N'Sungurlu Vergi Dairesi Müdürlüğü', N'SUNGURLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SUNGURLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'19', N'Çorum', N'Sungurlu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7433-9a50-598c47f8237b', N'19262', N'Hasanpaşa Vergi Dairesi Müdürlüğü', N'HASANPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HASANPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'19', N'Çorum', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba3-7c5e-aac9-b8a373c2e8a0', N'19263', N'Osmancık Vergi Dairesi Müdürlüğü', N'OSMANCIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'OSMANCIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'19', N'Çorum', N'Osmancık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7b9d-b6a8-04213307c15c', N'19264', N'İskilip Vergi Dairesi Müdürlüğü', N'İSKİLİP VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ISKILIP VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'19', N'Çorum', N'İskilip', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-73fd-8304-8ab8a69e765f', N'19265', N'Alaca Vergi Dairesi Müdürlüğü', N'ALACA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALACA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'19', N'Çorum', N'Alaca', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7302-b581-b6c46b4cd96d', N'19266', N'Kargı Vergi Dairesi Müdürlüğü', N'KARGI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARGI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'19', N'Çorum', N'Kargı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-762a-8b52-72501546ea0e', N'19267', N'Mecitözü Vergi Dairesi Müdürlüğü', N'MECİTÖZÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MECITOZU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'19', N'Çorum', N'Mecitözü', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7aa1-9033-a38442be0c49', N'19268', N'Bayat Vergi Dairesi Müdürlüğü', N'BAYAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BAYAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'19', N'Çorum', N'Bayat', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-799b-84e6-a1c8ce199b11', N'19269', N'Akşemseddin Vergi Dairesi Müdürlüğü', N'AKŞEMSEDDİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKSEMSEDDIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'19', N'Çorum', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7998-8778-c72f3d00b757', N'20201', N'Saraylar Vergi Dairesi Müdürlüğü', N'SARAYLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARAYLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-76d0-870c-729410f8e958', N'20202', N'Çınar Vergi Dairesi Müdürlüğü', N'ÇINAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7671-ae6f-9603edeefa01', N'20203', N'Gökpınar Vergi Dairesi Müdürlüğü', N'GÖKPINAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOKPINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7e34-9a43-987806cdc91b', N'20250', N'Denizli İhtisas Vergi Dairesi Müdürlüğü', N'DENİZLİ İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DENIZLI IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7eae-8a23-57810480cf73', N'20260', N'Sarayköy Vergi Dairesi Müdürlüğü', N'SARAYKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARAYKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Sarayköy', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7aa6-8e7c-33876dd55877', N'20261', N'Acıpayam Vergi Dairesi Müdürlüğü', N'ACIPAYAM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ACIPAYAM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Acıpayam', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7123-9212-4338e9a9cea6', N'20262', N'Tavas Vergi Dairesi Müdürlüğü', N'TAVAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TAVAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Tavas', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-78f9-b727-7771da29171d', N'20263', N'Buldan Vergi Dairesi Müdürlüğü', N'BULDAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BULDAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Buldan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-733b-9270-875bc97854c6', N'20264', N'Çal Vergi Dairesi Müdürlüğü', N'ÇAL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Çal', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-745e-a87c-d6a09bef0964', N'20265', N'Çivril Vergi Dairesi Müdürlüğü', N'ÇİVRİL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CIVRIL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Çivril', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-749b-b3f5-564c65464763', N'20266', N'Honaz Vergi Dairesi Müdürlüğü', N'HONAZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HONAZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Honaz', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-70d8-add5-7624b6062bfd', N'20267', N'Kale Vergi Dairesi Müdürlüğü', N'KALE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KALE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Kale', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7eed-9ac5-dd9942a22230', N'20268', N'Serinhisar Vergi Dairesi Müdürlüğü', N'SERİNHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SERINHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Serinhisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7b29-9cfb-e3b5830c3c0a', N'20269', N'Çameli Vergi Dairesi Müdürlüğü', N'ÇAMELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAMELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Çameli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-704f-972e-74cef99946e7', N'20270', N'Babadağ Vergi Dairesi Müdürlüğü', N'BABADAĞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BABADAG VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Babadağ', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7a08-bff4-8c950b6caa2f', N'20271', N'Bozkurt Vergi Dairesi Müdürlüğü', N'BOZKURT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOZKURT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Bozkurt', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-711a-9fa1-449a8c53c3ab', N'20272', N'Çardak Vergi Dairesi Müdürlüğü', N'ÇARDAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CARDAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Çardak', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7ccc-827b-37f1d75229bf', N'20273', N'Güney Vergi Dairesi Müdürlüğü', N'GÜNEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GUNEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Güney', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-70e0-b5ae-b1293157594e', N'20274', N'Bekilli Vergi Dairesi Müdürlüğü', N'BEKİLLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BEKILLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', N'Bekilli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7614-babb-1f83ad46cb5e', N'20275', N'Bayramyeri Vergi Dairesi Müdürlüğü', N'BAYRAMYERİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BAYRAMYERI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7399-bf8c-6c6e35c157ea', N'20280', N'Pamukkale Vergi Dairesi Müdürlüğü', N'PAMUKKALE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PAMUKKALE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'20', N'Denizli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-789d-baab-8bdba0c4731a', N'21251', N'Gökalp Vergi Dairesi Müdürlüğü', N'GÖKALP VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOKALP VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7a6d-b46d-a4ee9d7dce4c', N'21281', N'Süleyman Nazif Vergi Dairesi Müdürlüğü', N'SÜLEYMAN NAZİF VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SULEYMAN NAZIF VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-767d-9f89-a88be6c05eb5', N'21282', N'Cahit Sıtkı Tarancı Vergi Dairesi Müdürlüğü', N'CAHİT SITKI TARANCI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAHIT SITKI TARANCI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-753c-9a2f-1e0bb4003c1c', N'21283', N'Ergani Vergi Dairesi Müdürlüğü', N'ERGANİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERGANI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', N'Ergani', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7f69-866c-3367d9e83096', N'21284', N'Bismil Vergi Dairesi Müdürlüğü', N'BİSMİL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BISMIL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', N'Bismil', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7d2c-9689-e3bf1db50f16', N'21285', N'Silvan Vergi Dairesi Müdürlüğü', N'SİLVAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SILVAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', N'Silvan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7f6b-9e3d-be0822b20763', N'21286', N'Çınar Vergi Dairesi Müdürlüğü', N'ÇINAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', N'Çınar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-735e-91b4-2dd011e91d13', N'21287', N'Çermik Vergi Dairesi Müdürlüğü', N'ÇERMİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CERMIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', N'Çermik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-757f-a349-bcc8f88fabb4', N'21288', N'Hani Vergi Dairesi Müdürlüğü', N'HANİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HANI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', N'Hani', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-703e-aeb0-44f7ee6b406e', N'21289', N'Lice Vergi Dairesi Müdürlüğü', N'LİCE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'LICE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', N'Lice', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-7e90-a1ee-debb96f1f8b5', N'21290', N'Kayapınar Vergi Dairesi Müdürlüğü', N'KAYAPINAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAYAPINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'21', N'Diyarbakır', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-72d5-9321-7250b4fc3576', N'22201', N'Arda Vergi Dairesi Müdürlüğü', N'ARDA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARDA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'22', N'Edirne', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba4-768b-a817-cdd386e1bd81', N'22260', N'Kırkpınar Vergi Dairesi Müdürlüğü', N'KIRKPINAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIRKPINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'22', N'Edirne', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7da8-85db-4b5f3bc75f95', N'22261', N'Keşan Vergi Dairesi Müdürlüğü', N'KEŞAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KESAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'22', N'Edirne', N'Keşan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7649-94ac-3e4b6b873082', N'22262', N'Uzunköprü Vergi Dairesi Müdürlüğü', N'UZUNKÖPRÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'UZUNKOPRU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'22', N'Edirne', N'Uzunköprü', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7361-87f3-df5f9d6f4572', N'22263', N'Havsa Vergi Dairesi Müdürlüğü', N'HAVSA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HAVSA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'22', N'Edirne', N'Havsa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-784c-9c11-d8469f01e1b0', N'22264', N'İpsala Vergi Dairesi Müdürlüğü', N'İPSALA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IPSALA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'22', N'Edirne', N'İpsala', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7f23-99a8-6f2023a6a5ed', N'22265', N'Enez Vergi Dairesi Müdürlüğü', N'ENEZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ENEZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'22', N'Edirne', N'Enez', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-77ff-b630-72d733d6a2d5', N'22266', N'Meriç Vergi Dairesi Müdürlüğü', N'MERİÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MERIC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'22', N'Edirne', N'Meriç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7f13-bdb4-a84b38697466', N'22267', N'Tunca Vergi Dairesi Müdürlüğü', N'TUNCA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TUNCA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'22', N'Edirne', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7a76-8ab1-076d604e9a8a', N'23201', N'Harput Vergi Dairesi Müdürlüğü', N'HARPUT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HARPUT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'23', N'Elazığ', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7818-98bf-b5668240e677', N'23280', N'Hazar Vergi Dairesi Müdürlüğü', N'HAZAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HAZAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'23', N'Elazığ', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7384-b52a-0c18bbcc581a', N'23281', N'Karakoçan Vergi Dairesi Müdürlüğü', N'KARAKOÇAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARAKOCAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'23', N'Elazığ', N'Karakoçan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7b3a-80f4-9090a05c46cf', N'23282', N'Kovancılar Vergi Dairesi Müdürlüğü', N'KOVANCILAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOVANCILAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'23', N'Elazığ', N'Kovancılar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7db9-b707-f97031de9868', N'23283', N'Palu Vergi Dairesi Müdürlüğü', N'PALU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PALU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'23', N'Elazığ', N'Palu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7d32-a8d1-8d1a61d77864', N'23284', N'Elazığ Vergi Dairesi Müdürlüğü', N'ELAZIĞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ELAZIG VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'23', N'Elazığ', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7c86-aa63-360c8c4cdac9', N'24260', N'Fevzipaşa Vergi Dairesi Müdürlüğü', N'FEVZİPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'FEVZIPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'24', N'Erzincan', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7f9a-8b24-154a43879733', N'24261', N'Tercan Vergi Dairesi Müdürlüğü', N'TERCAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TERCAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'24', N'Erzincan', N'Tercan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7cac-b473-98115f6d9867', N'24262', N'Ergan Vergi Dairesi Müdürlüğü', N'ERGAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERGAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'24', N'Erzincan', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-727c-8556-f6fd7db80053', N'25251', N'Aziziye Vergi Dairesi Müdürlüğü', N'AZİZİYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AZIZIYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'25', N'Erzurum', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7517-9473-8dca9fc9937e', N'25252', N'Oltu Vergi Dairesi Müdürlüğü', N'OLTU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'OLTU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'25', N'Erzurum', N'Oltu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7377-9458-d95e964cf7b6', N'25280', N'Kazımkarabekir Vergi Dairesi Müdürlüğü', N'KAZIMKARABEKİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAZIMKARABEKIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'25', N'Erzurum', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7724-85f9-13b280c1d41c', N'25281', N'Horasan Vergi Dairesi Müdürlüğü', N'HORASAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HORASAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'25', N'Erzurum', N'Horasan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7abc-a25f-2d7cd34229de', N'25282', N'Pasinler Vergi Dairesi Müdürlüğü', N'PASİNLER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PASINLER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'25', N'Erzurum', N'Pasinler', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7d18-a522-da33e88f308e', N'25283', N'Aşkale Vergi Dairesi Müdürlüğü', N'AŞKALE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ASKALE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'25', N'Erzurum', N'Aşkale', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7ba2-b7d3-0d6da5c1fada', N'25284', N'Hınıs Vergi Dairesi Müdürlüğü', N'HINIS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HINIS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'25', N'Erzurum', N'Hınıs', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7bb9-a8cf-53b3d5bcc284', N'25285', N'İspir Vergi Dairesi Müdürlüğü', N'İSPİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ISPIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'25', N'Erzurum', N'İspir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7a16-92bc-28377f56bb02', N'25286', N'Karayazı Vergi Dairesi Müdürlüğü', N'KARAYAZI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARAYAZI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'25', N'Erzurum', N'Karayazı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7a1d-997d-1b3e5ef83474', N'25287', N'Palandöken Vergi Dairesi Müdürlüğü', N'PALANDÖKEN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PALANDOKEN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'25', N'Erzurum', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7106-b92c-3eb7fdb91737', N'26250', N'Eskişehir Defterdarlığı', N'ESKİŞEHİR DEFTERDARLIĞI', N'ESKISEHIR DEFTERDARLIGI', N'Defterdarlik', N'26', N'Eskişehir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7ccf-b027-c5d44e3117e2', N'27202', N'Nizip Vergi Dairesi Müdürlüğü', N'NİZİP VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NIZIP VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', N'Nizip', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7177-8a3c-c4e60ddd7acf', N'27203', N'İslahiye Vergi Dairesi Müdürlüğü', N'İSLAHİYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ISLAHIYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', N'İslahiye', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-79b2-a965-d7d44f7164b0', N'27250', N'Gaziantep İhtisas Vergi Dairesi Müdürlüğü', N'GAZİANTEP İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GAZIANTEP IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7f57-a5ef-467899577751', N'27251', N'Suburcu Vergi Dairesi Müdürlüğü', N'SUBURCU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SUBURCU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7c12-b52c-59bcb4078637', N'27252', N'Şehitkamil Vergi Dairesi Müdürlüğü', N'ŞEHİTKAMİL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEHITKAMIL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7cbc-840b-ff6dda037010', N'27253', N'Şahinbey Vergi Dairesi Müdürlüğü', N'ŞAHİNBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SAHINBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7eaa-b53b-afbfcd9db992', N'27254', N'Gazikent Vergi Dairesi Müdürlüğü', N'GAZİKENT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GAZIKENT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-75fb-9a93-454da1ec6843', N'27255', N'Kozanlı Vergi Dairesi Müdürlüğü', N'KOZANLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOZANLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7f99-9bf2-1a48db64dafd', N'27256', N'Oğuzeli Vergi Dairesi Müdürlüğü', N'OĞUZELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'OGUZELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', N'Oğuzeli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7275-8bda-57744759f2d7', N'27257', N'Nurdağı Vergi Dairesi Müdürlüğü', N'NURDAĞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NURDAGI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', N'Nurdağı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7709-8e91-87e51c43cda9', N'27258', N'Araban Vergi Dairesi Müdürlüğü', N'ARABAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARABAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', N'Araban', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7942-b372-945991da0b44', N'27259', N'Yavuzeli Vergi Dairesi Müdürlüğü', N'YAVUZELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YAVUZELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'27', N'Gaziantep', N'Yavuzeli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7313-894f-a8b7c6be249f', N'28260', N'Giresun Vergi Dairesi Müdürlüğü', N'GİRESUN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GIRESUN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba5-7394-8691-638fae4a1dea', N'28261', N'Bulancak Vergi Dairesi Müdürlüğü', N'BULANCAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BULANCAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', N'Bulancak', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7081-9be1-7c640d679cd4', N'28262', N'Tirebolu Vergi Dairesi Müdürlüğü', N'TİREBOLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TIREBOLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', N'Tirebolu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-79ab-905a-3f2354c326ae', N'28263', N'Görele Vergi Dairesi Müdürlüğü', N'GÖRELE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GORELE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', N'Görele', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7769-b0d7-0b3cc33568e7', N'28264', N'Espiye Vergi Dairesi Müdürlüğü', N'ESPİYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ESPIYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', N'Espiye', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7bea-93ec-275acfeb9d02', N'28265', N'Dereli Vergi Dairesi Müdürlüğü', N'DERELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DERELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', N'Dereli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-733a-ad4d-caff9abd0093', N'28266', N'Keşap Vergi Dairesi Müdürlüğü', N'KEŞAP VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KESAP VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', N'Keşap', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-725b-9745-c0e50379576d', N'28267', N'Şebinkarahisar Vergi Dairesi Müdürlüğü', N'ŞEBİNKARAHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEBINKARAHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', N'Şebinkarahisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-751e-9aeb-8a7753c41e6e', N'28268', N'Eynesil Vergi Dairesi Müdürlüğü', N'EYNESİL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EYNESIL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', N'Eynesil', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7cff-9fcb-6109911a465e', N'28269', N'Piraziz Vergi Dairesi Müdürlüğü', N'PİRAZİZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PIRAZIZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', N'Piraziz', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-76c1-b926-fe8f62a79cb5', N'28270', N'Yağlıdere Vergi Dairesi Müdürlüğü', N'YAĞLIDERE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YAGLIDERE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', N'Yağlıdere', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7cf9-adaf-9d3eb12a8ece', N'28271', N'Ada Vergi Dairesi Müdürlüğü', N'ADA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ADA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'28', N'Giresun', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7d28-8859-034ee5b17c80', N'29260', N'Gümüşhane Vergi Dairesi Müdürlüğü', N'GÜMÜŞHANE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GUMUSHANE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'29', N'Gümüşhane', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7c80-a7a4-1cfb96ce7137', N'29261', N'Kelkit Vergi Dairesi Müdürlüğü', N'KELKİT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KELKIT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'29', N'Gümüşhane', N'Kelkit', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7b5c-ae48-e5171aec4368', N'29262', N'Şiran Vergi Dairesi Müdürlüğü', N'ŞİRAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SIRAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'29', N'Gümüşhane', N'Şiran', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7bca-8738-4ae8a3462fe3', N'29263', N'Torul Vergi Dairesi Müdürlüğü', N'TORUL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TORUL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'29', N'Gümüşhane', N'Torul', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7d29-8cd7-a7f117ce66e9', N'29264', N'Kürtün Vergi Dairesi Müdürlüğü', N'KÜRTÜN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KURTUN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'29', N'Gümüşhane', N'Kürtün', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-71d2-bf60-1f01dc36b067', N'30260', N'Hakkari Vergi Dairesi Müdürlüğü', N'HAKKARİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HAKKARI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'30', N'Hakkari', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7fc2-9a50-bc3f5ff39225', N'30261', N'Yüksekova Vergi Dairesi Müdürlüğü', N'YÜKSEKOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YUKSEKOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'30', N'Hakkari', N'Yüksekova', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-74b1-8fe1-a8c8e78f76be', N'30262', N'Şemdinli Vergi Dairesi Müdürlüğü', N'ŞEMDİNLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEMDINLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'30', N'Hakkari', N'Şemdinli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7d4b-b435-717d54de2ad7', N'31201', N'23 Temmuz Vergi Dairesi Müdürlüğü', N'23 TEMMUZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'23 TEMMUZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-74a2-9e40-d3e4e50bbfd8', N'31202', N'Sahil Vergi Dairesi Müdürlüğü', N'SAHİL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SAHIL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'İskenderun', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-71fb-b18e-582e88b67c42', N'31203', N'Antakya Vergi Dairesi Müdürlüğü', N'ANTAKYA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ANTAKYA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7efc-8391-3771a99a4a72', N'31260', N'Dörtyol Vergi Dairesi Müdürlüğü', N'DÖRTYOL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DORTYOL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'Dörtyol', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7d34-9bcc-2e54dc490fed', N'31261', N'Kırıkhan Vergi Dairesi Müdürlüğü', N'KIRIKHAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIRIKHAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'Kırıkhan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7214-9060-d45244f70ae1', N'31262', N'Reyhanlı Vergi Dairesi Müdürlüğü', N'REYHANLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'REYHANLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'Reyhanlı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-78be-9c5f-74f5f101315b', N'31263', N'Samandağ Vergi Dairesi Müdürlüğü', N'SAMANDAĞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SAMANDAG VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'Samandağ', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7d12-8792-3be2677ea169', N'31264', N'Hassa Vergi Dairesi Müdürlüğü', N'HASSA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HASSA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'Hassa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7814-9657-901bb8d714de', N'31265', N'Yayladağı Vergi Dairesi Müdürlüğü', N'YAYLADAĞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YAYLADAGI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'Yayladağı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-749f-ae43-34a489381084', N'31267', N'Altınözü Vergi Dairesi Müdürlüğü', N'ALTINÖZÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALTINOZU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'Altınözü', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7fb6-846c-7cb30d1a84e0', N'31268', N'Belen Vergi Dairesi Müdürlüğü', N'BELEN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BELEN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'Belen', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7a67-a9e3-de387302f3f0', N'31280', N'Şükrükanatlı Vergi Dairesi Müdürlüğü', N'ŞÜKRÜKANATLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SUKRUKANATLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7696-906b-dfbffa5c6a35', N'31281', N'Akdeniz Vergi Dairesi Müdürlüğü', N'AKDENİZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKDENIZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'İskenderun', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7014-9ae3-c00d16b44193', N'31282', N'Erzin Vergi Dairesi Müdürlüğü', N'ERZİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERZIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'Erzin', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7204-8496-cc72d81b56b2', N'31283', N'Kumlu Vergi Dairesi Müdürlüğü', N'KUMLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KUMLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'Kumlu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7d8f-8edd-bedc476ae575', N'31290', N'Asım Gündüz Vergi Dairesi Müdürlüğü', N'ASIM GÜNDÜZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ASIM GUNDUZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'31', N'Hatay', N'İskenderun', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-71a2-ae9d-23d60d7ccb0b', N'32201', N'Davraz Vergi Dairesi Müdürlüğü', N'DAVRAZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DAVRAZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'32', N'Isparta', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7ba2-b51b-c642fa8aebcc', N'32260', N'Kaymakkapı Vergi Dairesi Müdürlüğü', N'KAYMAKKAPI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAYMAKKAPI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'32', N'Isparta', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-7f21-89e6-04286ebfe400', N'32261', N'Eğirdir Vergi Dairesi Müdürlüğü', N'EĞİRDİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EGIRDIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'32', N'Isparta', N'Eğirdir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba6-74ae-827f-5d0485b5b4d2', N'32262', N'Yalvaç Vergi Dairesi Müdürlüğü', N'YALVAÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YALVAC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'32', N'Isparta', N'Yalvaç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7bb5-9da3-49526d2b0af2', N'32263', N'Şarkikaraağaç Vergi Dairesi Müdürlüğü', N'ŞARKİKARAAĞAÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARKIKARAAGAC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'32', N'Isparta', N'Şarkikaraağaç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-79f0-9544-c6486b554740', N'32264', N'Keçiborlu Vergi Dairesi Müdürlüğü', N'KEÇİBORLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KECIBORLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'32', N'Isparta', N'Keçiborlu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7847-8d5c-294ec7832eda', N'32265', N'Senirkent Vergi Dairesi Müdürlüğü', N'SENİRKENT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SENIRKENT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'32', N'Isparta', N'Senirkent', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-78c0-93a3-2a5b454bf89f', N'32266', N'Gelendost Vergi Dairesi Müdürlüğü', N'GELENDOST VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GELENDOST VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'32', N'Isparta', N'Gelendost', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7181-a9fd-e8e52fbe153a', N'32267', N'Gülkent Vergi Dairesi Müdürlüğü', N'GÜLKENT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GULKENT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'32', N'Isparta', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-71fc-8d14-bfd8cef13c69', N'33201', N'Erdemli Vergi Dairesi Müdürlüğü', N'ERDEMLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERDEMLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', N'Erdemli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7710-b5ec-a13a81568f0d', N'33202', N'Silifke Vergi Dairesi Müdürlüğü', N'SİLİFKE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SILIFKE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', N'Silifke', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-744e-afbf-67d234707dad', N'33203', N'Anamur Vergi Dairesi Müdürlüğü', N'ANAMUR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ANAMUR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', N'Anamur', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7b48-9a53-5fd9a46bd976', N'33204', N'Kızılmurat Vergi Dairesi Müdürlüğü', N'KIZILMURAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIZILMURAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', N'Tarsus', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7f65-88a6-025d650bef18', N'33205', N'Şehitkerim Vergi Dairesi Müdürlüğü', N'ŞEHİTKERİM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEHITKERIM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', N'Tarsus', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-75b1-ba85-8be4f8296a41', N'33250', N'İstiklal Vergi Dairesi Müdürlüğü', N'İSTİKLAL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ISTIKLAL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7dd3-929b-ce6e6bc0d3d8', N'33252', N'Uray Vergi Dairesi Müdürlüğü', N'URAY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'URAY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-73af-af19-50c601186a2f', N'33254', N'Liman Vergi Dairesi Müdürlüğü', N'LİMAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'LIMAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7949-a724-2d0d5e34966d', N'33255', N'Toros Vergi Dairesi Müdürlüğü', N'TOROS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TOROS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7435-97e3-fa330d42b922', N'33256', N'Mersin İhtisas Vergi Dairesi Müdürlüğü', N'MERSİN İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MERSIN IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7468-9640-3542a91e50d0', N'33257', N'Mut Vergi Dairesi Müdürlüğü', N'MUT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MUT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', N'Mut', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7de7-9d5c-eb99ac087d74', N'33258', N'Bozyazı Vergi Dairesi Müdürlüğü', N'BOZYAZI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOZYAZI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', N'Bozyazı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7b1d-b6d9-70e3c1a9af1d', N'33259', N'Gülnar Vergi Dairesi Müdürlüğü', N'GÜLNAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GULNAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', N'Gülnar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7f7f-acc6-e2d5eaa72274', N'33260', N'Aydıncık Vergi Dairesi Müdürlüğü', N'AYDINCIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AYDINCIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'33', N'Mersin', N'Aydıncık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-73c2-804c-cd20cee1c8ec', N'34203', N'Silivri Vergi Dairesi Müdürlüğü', N'SİLİVRİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SILIVRI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', N'Silivri', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7fa3-bafa-a955ecbc6bc9', N'34204', N'Büyükçekmece Vergi Dairesi Müdürlüğü', N'BÜYÜKÇEKMECE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BUYUKCEKMECE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', N'Büyükçekmece', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7183-bae7-11e3b1f81043', N'34205', N'Şile Vergi Dairesi Müdürlüğü', N'ŞİLE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SILE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', N'Şile', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7a1a-98aa-d0183b4d58c2', N'34207', N'Büyük Mükellefler Vergi Dairesi Müdürlüğü', N'BÜYÜK MÜKELLEFLER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BUYUK MUKELLEFLER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-79e2-93a8-657ddc1d2238', N'34220', N'Haliç İhtisas Vergi Dairesi Müdürlüğü', N'HALİÇ İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HALIC IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-72b4-bc07-f09133f2e07e', N'34221', N'Vatan İhtisas Vergi Dairesi Müdürlüğü', N'VATAN İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'VATAN IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-79ea-b74b-9a9152e76a29', N'34222', N'Çamlıca İhtisas Vergi Dairesi Müdürlüğü', N'ÇAMLICA İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAMLICA IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7001-9fad-4206c4492f00', N'34223', N'Alemdağ Vergi Dairesi Müdürlüğü', N'ALEMDAĞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALEMDAG VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-701b-a9b8-32a1680019d3', N'34224', N'Yenikapı Vergi Dairesi Müdürlüğü', N'YENİKAPI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YENIKAPI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7cda-8b7c-6019b51f2a0d', N'34231', N'Boğaziçi Kurumlar Vergi Dairesi Müdürlüğü', N'BOĞAZİÇİ KURUMLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOGAZICI KURUMLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-745a-a6dd-16c88f607eff', N'34232', N'Marmara Kurumlar Vergi Dairesi Müdürlüğü', N'MARMARA KURUMLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MARMARA KURUMLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-799d-bbb8-13cf33e0af6e', N'34234', N'Davutpaşa Vergi Dairesi Müdürlüğü', N'DAVUTPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DAVUTPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-7d16-ae9b-5390f35591a9', N'34235', N'Esenler Vergi Dairesi Müdürlüğü', N'ESENLER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ESENLER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-753e-9991-0980ceae7748', N'34236', N'Fatih Vergi Dairesi Müdürlüğü', N'FATİH VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'FATIH VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba7-75f1-bdaa-ed7991dfdc9d', N'34237', N'Küçükköy Vergi Dairesi Müdürlüğü', N'KÜÇÜKKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KUCUKKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-724b-8eff-7c4f0e9ec45f', N'34239', N'Merter Vergi Dairesi Müdürlüğü', N'MERTER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MERTER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7b14-961c-983eb068cc8d', N'34242', N'Sultanbeyli Vergi Dairesi Müdürlüğü', N'SULTANBEYLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SULTANBEYLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-709c-ac7e-50de14c78bbc', N'34244', N'Anadolu Kurumlar Vergi Dairesi Müdürlüğü', N'ANADOLU KURUMLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ANADOLU KURUMLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7859-bc0a-0100b31bf139', N'34245', N'Tuzla Vergi Dairesi Müdürlüğü', N'TUZLA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TUZLA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7b5f-bd50-2c8a31faafb5', N'34246', N'Kozyatağı Vergi Dairesi Müdürlüğü', N'KOZYATAĞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOZYATAGI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7c44-a765-547906231576', N'34247', N'Maslak Vergi Dairesi Müdürlüğü', N'MASLAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MASLAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7c47-b05c-d82cdfc5df37', N'34248', N'Zincirlikuyu Vergi Dairesi Müdürlüğü', N'ZİNCİRLİKUYU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ZINCIRLIKUYU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-70f6-aec1-d3f62beeb387', N'34249', N'İkitelli Vergi Dairesi Müdürlüğü', N'İKİTELLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IKITELLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7c42-8269-3033a58b303e', N'34251', N'Beşiktaş Vergi Dairesi Müdürlüğü', N'BEŞİKTAŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BESIKTAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7dee-9159-e11a4239087e', N'34252', N'Ümraniye Vergi Dairesi Müdürlüğü', N'ÜMRANİYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'UMRANIYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7e2c-a2f2-c469f224db7a', N'34253', N'Yeditepe Veraset ve Harçlar Vergi Dairesi Müdürlüğü', N'YEDİTEPE VERASET VE HARÇLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YEDITEPE VERASET VE HARCLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-70aa-a2c2-06e1e5141a6b', N'34254', N'Kasımpaşa Vergi Dairesi Müdürlüğü', N'KASIMPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KASIMPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7a23-9b67-d33a7d8e58c9', N'34255', N'Erenköy Vergi Dairesi Müdürlüğü', N'ERENKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERENKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7820-9ccb-4f45e05860cf', N'34256', N'Hisar Veraset ve Harçlar Vergi Dairesi Müdürlüğü', N'HİSAR VERASET VE HARÇLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HISAR VERASET VE HARCLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7b85-b631-6c3f32090cab', N'34257', N'Tuna Vergi Dairesi Müdürlüğü', N'TUNA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TUNA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7dad-bfe7-3d1cce00ac93', N'34258', N'Rıhtım Veraset ve Harçlar Vergi Dairesi Müdürlüğü', N'RIHTIM VERASET VE HARÇLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'RIHTIM VERASET VE HARCLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7778-bc09-b298c3187fad', N'34259', N'Güngören Vergi Dairesi Müdürlüğü', N'GÜNGÖREN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GUNGOREN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7406-8341-9c132438407a', N'34260', N'Kocasinan Vergi Dairesi Müdürlüğü', N'KOCASİNAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOCASINAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7b14-b87e-faa3126fb159', N'34261', N'Güneşli Vergi Dairesi Müdürlüğü', N'GÜNEŞLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GUNESLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7ec1-8959-0a5d0854744e', N'34262', N'Küçükyalı Vergi Dairesi Müdürlüğü', N'KÜÇÜKYALI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KUCUKYALI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-72f4-a9df-a66f4c3d39e1', N'34263', N'Pendik Vergi Dairesi Müdürlüğü', N'PENDİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PENDIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7de6-8838-ab12b9389f23', N'34264', N'Bayrampaşa Vergi Dairesi Müdürlüğü', N'BAYRAMPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BAYRAMPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-74f6-9641-bd9c6cbb829f', N'34265', N'Beyazıt Vergi Dairesi Müdürlüğü', N'BEYAZIT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BEYAZIT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7955-9341-9b2132afaeb4', N'34266', N'Beyoğlu Vergi Dairesi Müdürlüğü', N'BEYOĞLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BEYOGLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7cbb-bce8-ec948097d9a1', N'34269', N'Gaziosmanpaşa Vergi Dairesi Müdürlüğü', N'GAZİOSMANPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GAZIOSMANPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-71c6-9d89-f9c140be9b3b', N'34270', N'Göztepe Vergi Dairesi Müdürlüğü', N'GÖZTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOZTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7e96-baa9-a60578de7751', N'34271', N'Hocapaşa Vergi Dairesi Müdürlüğü', N'HOCAPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HOCAPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7867-b8a0-9941c670d674', N'34272', N'Kadıköy Vergi Dairesi Müdürlüğü', N'KADIKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KADIKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7455-be77-e6b47ebfcd92', N'34273', N'Kocamustafapaşa Vergi Dairesi Müdürlüğü', N'KOCAMUSTAFAPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOCAMUSTAFAPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7552-9721-76c576dc2ff6', N'34274', N'Mecidiyeköy Vergi Dairesi Müdürlüğü', N'MECİDİYEKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MECIDIYEKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba8-7ed4-a94d-eeb6b6ae0486', N'34276', N'Şişli Vergi Dairesi Müdürlüğü', N'ŞİŞLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SISLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-70f4-925c-ca51ffde9327', N'34277', N'Üsküdar Vergi Dairesi Müdürlüğü', N'ÜSKÜDAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'USKUDAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7a70-846b-b181d4bf6d39', N'34278', N'Halkalı Vergi Dairesi Müdürlüğü', N'HALKALI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HALKALI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7f66-8c6c-cca7ed9a0f5c', N'34279', N'Kağıthane Vergi Dairesi Müdürlüğü', N'KAĞITHANE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAGITHANE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-79ee-bd79-4a63296e4eea', N'34280', N'Zeytinburnu Vergi Dairesi Müdürlüğü', N'ZEYTİNBURNU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ZEYTINBURNU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-76a2-b713-5d869852a48e', N'34281', N'Beykoz Vergi Dairesi Müdürlüğü', N'BEYKOZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BEYKOZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-71ac-9a18-b2cda257bb24', N'34283', N'Sarıyer Vergi Dairesi Müdürlüğü', N'SARIYER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARIYER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7597-9892-c88c3acf0c38', N'34284', N'Bakırköy Vergi Dairesi Müdürlüğü', N'BAKIRKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BAKIRKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7497-9072-7578d5b61483', N'34285', N'Kartal Vergi Dairesi Müdürlüğü', N'KARTAL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARTAL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7b0c-91d6-194b6c531f46', N'34287', N'Nakil Vasıtaları Vergi Dairesi Müdürlüğü', N'NAKİL VASITALARI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NAKIL VASITALARI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-759d-a0c8-1f20bf89548e', N'34288', N'Sarıgazi Vergi Dairesi Müdürlüğü', N'SARIGAZİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARIGAZI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-79f7-9a66-271c6d7997dd', N'34291', N'Atışalanı Vergi Dairesi Müdürlüğü', N'ATIŞALANI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ATISALANI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-772e-9e19-8db4406d76ad', N'34292', N'Yakacık Vergi Dairesi Müdürlüğü', N'YAKACIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YAKACIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7332-8e39-58ce8402db27', N'34293', N'Yenibosna Vergi Dairesi Müdürlüğü', N'YENİBOSNA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YENIBOSNA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7f94-b6ac-1ca67d72cfd0', N'34294', N'Avcılar Vergi Dairesi Müdürlüğü', N'AVCILAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AVCILAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-72a4-8ec9-4e0df71d0839', N'34295', N'Adalar Vergi Dairesi Müdürlüğü', N'ADALAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ADALAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', N'Adalar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-73ed-b776-ba663a03a914', N'34296', N'Küçükçekmece Vergi Dairesi Müdürlüğü', N'KÜÇÜKÇEKMECE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KUCUKCEKMECE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-70e0-980d-f0fec83c42c5', N'34297', N'Beylikdüzü Vergi Dairesi Müdürlüğü', N'BEYLİKDÜZÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BEYLIKDUZU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7985-a38a-f2398428627b', N'34298', N'Esenyurt Vergi Dairesi Müdürlüğü', N'ESENYURT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ESENYURT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7708-99d9-95c18ff315a5', N'34299', N'Başakşehir Vergi Dairesi Müdürlüğü', N'BAŞAKŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BASAKSEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'34', N'İstanbul', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-74f3-ba78-a58bd5a7e73c', N'35201', N'Bayındır Vergi Dairesi Müdürlüğü', N'BAYINDIR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BAYINDIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Bayındır', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-75e4-a453-6efe8a5f8c51', N'35202', N'Bergama Vergi Dairesi Müdürlüğü', N'BERGAMA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BERGAMA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Bergama', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7d76-8e10-4599c7d43916', N'35203', N'Menemen Vergi Dairesi Müdürlüğü', N'MENEMEN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MENEMEN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Menemen', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-739e-be33-9dcd482f3632', N'35204', N'Ödemiş Vergi Dairesi Müdürlüğü', N'ÖDEMİŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ODEMIS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Ödemiş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-737d-a2a8-ca27db1a62c1', N'35205', N'Tire Vergi Dairesi Müdürlüğü', N'TİRE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TIRE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Tire', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-76a1-8196-5a019f977758', N'35206', N'Torbalı Vergi Dairesi Müdürlüğü', N'TORBALI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TORBALI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Torbalı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-763e-b43e-83e8bb1164b7', N'35207', N'Kemalpaşa Vergi Dairesi Müdürlüğü', N'KEMALPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KEMALPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Kemalpaşa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2ba9-7299-abec-e53ba0cc7f0c', N'35208', N'Urla Vergi Dairesi Müdürlüğü', N'URLA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'URLA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Urla', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7a49-9afc-d403181a3f17', N'35209', N'Selçuk Vergi Dairesi Müdürlüğü', N'SELÇUK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SELCUK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Selçuk', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-72b4-9eb0-369cde631e02', N'35210', N'Kınık Vergi Dairesi Müdürlüğü', N'KINIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KINIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Kınık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7e68-9907-2af7fdf55d82', N'35211', N'Kiraz Vergi Dairesi Müdürlüğü', N'KİRAZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIRAZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Kiraz', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7862-8346-79dd13016381', N'35212', N'Çeşme Vergi Dairesi Müdürlüğü', N'ÇEŞME VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CESME VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Çeşme', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-768b-b384-b2408904acfa', N'35213', N'Aliağa Vergi Dairesi Müdürlüğü', N'ALİAĞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALIAGA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Aliağa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7031-9f70-b39925a32b13', N'35215', N'Menderes Vergi Dairesi Müdürlüğü', N'MENDERES VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MENDERES VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Menderes', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7103-9231-1514f0b95c7c', N'35250', N'İzmir İhtisas Vergi Dairesi Müdürlüğü', N'İZMİR İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IZMIR IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7f84-a715-9c8003613fd7', N'35251', N'9 Eylül Vergi Dairesi Müdürlüğü', N'9 EYLÜL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'9 EYLUL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7bd3-9fcd-89e22329ac6c', N'35252', N'Yamanlar Vergi Dairesi Müdürlüğü', N'YAMANLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YAMANLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7079-a104-13a3d6cd64ff', N'35254', N'Belkahve Vergi Dairesi Müdürlüğü', N'BELKAHVE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BELKAHVE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-74d8-ad3f-65841835e1e3', N'35256', N'Karşıyaka Vergi Dairesi Müdürlüğü', N'KARŞIYAKA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARSIYAKA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7c4a-8dc7-5bde313637b2', N'35257', N'Kemeraltı Vergi Dairesi Müdürlüğü', N'KEMERALTI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KEMERALTI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-75b5-9967-30fef0b2d004', N'35258', N'Konak Vergi Dairesi Müdürlüğü', N'KONAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KONAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7787-8f26-f1c68c063dee', N'35259', N'Kordon Vergi Dairesi Müdürlüğü', N'KORDON VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KORDON VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7b35-b53a-609f9bb52bed', N'35260', N'Şirinyer Vergi Dairesi Müdürlüğü', N'ŞİRİNYER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SIRINYER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7bab-9ea7-50f77487b0b3', N'35261', N'Kadifekale Vergi Dairesi Müdürlüğü', N'KADİFEKALE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KADIFEKALE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7534-bf64-0133c49326e3', N'35262', N'Taşıtlar Vergi Dairesi Müdürlüğü', N'TAŞITLAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TASITLAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7dab-9853-7b7ead1f2a9f', N'35263', N'Hasan Tahsin Vergi Dairesi Müdürlüğü', N'HASAN TAHSİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HASAN TAHSIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7cd6-b00d-1b3d9c3d1573', N'35264', N'Bornova Vergi Dairesi Müdürlüğü', N'BORNOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BORNOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7375-89c8-327776d4fa30', N'35266', N'Balçova Vergi Dairesi Müdürlüğü', N'BALÇOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BALCOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7419-88c9-63c97376996d', N'35267', N'Gaziemir Vergi Dairesi Müdürlüğü', N'GAZİEMİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GAZIEMIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7a78-8b17-80ff111f3272', N'35268', N'Ege Vergi Dairesi Müdürlüğü', N'EGE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EGE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-781c-8caa-0f2baef906f8', N'35269', N'Çiğli Vergi Dairesi Müdürlüğü', N'ÇİĞLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CIGLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baa-7bee-af1d-83a710c2e74d', N'35270', N'Çakabey İhtisas Vergi Dairesi Müdürlüğü', N'ÇAKABEY İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAKABEY IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7558-bd6f-42c15eebd664', N'35271', N'Dikili Vergi Dairesi Müdürlüğü', N'DİKİLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DIKILI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Dikili', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7ed3-b4fd-675e637524c0', N'35272', N'Seferihisar Vergi Dairesi Müdürlüğü', N'SEFERİHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEFERIHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Seferihisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-75fb-93c5-5ac091b74ff0', N'35273', N'Foça Vergi Dairesi Müdürlüğü', N'FOÇA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'FOCA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Foça', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-798a-84f1-95f49efec550', N'35274', N'Karaburun Vergi Dairesi Müdürlüğü', N'KARABURUN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARABURUN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Karaburun', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7fbc-8cd8-da398bbfa5aa', N'35275', N'Beydağ Vergi Dairesi Müdürlüğü', N'BEYDAĞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BEYDAG VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'35', N'İzmir', N'Beydağ', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7fcc-8b60-9738196398f5', N'36260', N'Kars Vergi Dairesi Müdürlüğü', N'KARS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'36', N'Kars', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7c1a-b120-8653781fc5b3', N'36261', N'Sarıkamış Vergi Dairesi Müdürlüğü', N'SARIKAMIŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARIKAMIS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'36', N'Kars', N'Sarıkamış', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7f92-9ebd-edf18d57cec9', N'36262', N'Kağızman Vergi Dairesi Müdürlüğü', N'KAĞIZMAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAGIZMAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'36', N'Kars', N'Kağızman', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-719a-81af-7ce466a65f9a', N'36263', N'Selim Vergi Dairesi Müdürlüğü', N'SELİM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SELIM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'36', N'Kars', N'Selim', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7a03-bafb-361dd6c5198c', N'36264', N'Kafkas Vergi Dairesi Müdürlüğü', N'KAFKAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAFKAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'36', N'Kars', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-77ca-9948-0cfa9136fafc', N'37260', N'Kastamonu Vergi Dairesi Müdürlüğü', N'KASTAMONU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KASTAMONU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7f4c-8f8a-75f7a5469bfd', N'37261', N'Tosya Vergi Dairesi Müdürlüğü', N'TOSYA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TOSYA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', N'Tosya', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7fb8-9a8f-a73e2eb1fdfd', N'37262', N'Taşköprü Vergi Dairesi Müdürlüğü', N'TAŞKÖPRÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TASKOPRU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', N'Taşköprü', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7d5a-851b-3b08041e51c2', N'37263', N'Cide Vergi Dairesi Müdürlüğü', N'CİDE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CIDE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', N'Cide', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7b77-84e9-d4e3f0be48cf', N'37264', N'İnebolu Vergi Dairesi Müdürlüğü', N'İNEBOLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'INEBOLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', N'İnebolu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7e28-bad3-c6a045d89167', N'37265', N'Araç Vergi Dairesi Müdürlüğü', N'ARAÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARAC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', N'Araç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7c92-8aac-ee8e56f15f9a', N'37266', N'Devrekani Vergi Dairesi Müdürlüğü', N'DEVREKANİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DEVREKANI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', N'Devrekani', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-753a-a97d-8a57bb1bb76e', N'37267', N'Azdavay Vergi Dairesi Müdürlüğü', N'AZDAVAY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AZDAVAY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', N'Azdavay', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7e9a-9e6c-7b7bd4da4ae7', N'37268', N'Bozkurt Vergi Dairesi Müdürlüğü', N'BOZKURT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOZKURT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', N'Bozkurt', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-705e-ad0d-0a67426c9ece', N'37269', N'Daday Vergi Dairesi Müdürlüğü', N'DADAY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DADAY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', N'Daday', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7340-96bd-f6850e95b41d', N'37270', N'Atabey Vergi Dairesi Müdürlüğü', N'ATABEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ATABEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'37', N'Kastamonu', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7066-b84c-46b9098e1057', N'38201', N'Develi Vergi Dairesi Müdürlüğü', N'DEVELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DEVELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', N'Develi', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7d44-954d-9bc8496bcd8b', N'38202', N'Pınarbaşı Vergi Dairesi Müdürlüğü', N'PINARBAŞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PINARBASI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', N'Pınarbaşı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-72aa-a976-f6bc0974f979', N'38203', N'Bünyan Vergi Dairesi Müdürlüğü', N'BÜNYAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BUNYAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', N'Bünyan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7f11-acb8-5ae35c597af7', N'38250', N'Kayseri İhtisas Vergi Dairesi Müdürlüğü', N'KAYSERİ İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAYSERI IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7280-8e57-05cea70274e9', N'38251', N'Mimar Sinan Vergi Dairesi Müdürlüğü', N'MİMAR SİNAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MIMAR SINAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-7cf0-947d-4a4526440302', N'38252', N'Erciyes Vergi Dairesi Müdürlüğü', N'ERCİYES VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERCIYES VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bab-75a1-ae7b-71680bda746a', N'38253', N'Kaleönü Vergi Dairesi Müdürlüğü', N'KALEÖNÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KALEONU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7480-bc74-e3a732381ab1', N'38254', N'Gevher Nesibe Vergi Dairesi Müdürlüğü', N'GEVHER NESİBE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GEVHER NESIBE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7e5b-9a42-d829688e529d', N'38255', N'Yahyalı Vergi Dairesi Müdürlüğü', N'YAHYALI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YAHYALI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', N'Yahyalı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7d82-a46a-5d1033a818f5', N'38256', N'İncesu Vergi Dairesi Müdürlüğü', N'İNCESU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'INCESU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', N'İncesu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7360-8176-e693a83840ab', N'38257', N'Tomarza Vergi Dairesi Müdürlüğü', N'TOMARZA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TOMARZA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', N'Tomarza', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7eb2-a91e-c6e28fe0c94c', N'38258', N'Yeşilhisar Vergi Dairesi Müdürlüğü', N'YEŞİLHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YESILHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', N'Yeşilhisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7f33-85cd-562898399a2b', N'38259', N'Sarız Vergi Dairesi Müdürlüğü', N'SARIZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARIZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', N'Sarız', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7f17-86fb-d709f2c1f7d3', N'38260', N'Kültepe Vergi Dairesi Müdürlüğü', N'KÜLTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KULTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'38', N'Kayseri', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-76d8-bf3c-509d40bff76a', N'39260', N'Kırklareli Vergi Dairesi Müdürlüğü', N'KIRKLARELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIRKLARELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'39', N'Kırklareli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-72c5-9742-de7e7b65f4d3', N'39261', N'Lüleburgaz Vergi Dairesi Müdürlüğü', N'LÜLEBURGAZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'LULEBURGAZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'39', N'Kırklareli', N'Lüleburgaz', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-706c-bb09-075c3cbe609c', N'39262', N'Babaeski Vergi Dairesi Müdürlüğü', N'BABAESKİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BABAESKI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'39', N'Kırklareli', N'Babaeski', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7a82-b3aa-cc429b7f893d', N'39263', N'Pınarhisar Vergi Dairesi Müdürlüğü', N'PINARHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PINARHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'39', N'Kırklareli', N'Pınarhisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7eb4-97f8-5f8bf1a0f485', N'39264', N'Vize Vergi Dairesi Müdürlüğü', N'VİZE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'VIZE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'39', N'Kırklareli', N'Vize', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7e21-9598-6db8109b4855', N'39265', N'Demirköy Vergi Dairesi Müdürlüğü', N'DEMİRKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DEMIRKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'39', N'Kırklareli', N'Demirköy', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7877-877d-d755631e1f29', N'39266', N'Kırk Şehitler Vergi Dairesi Müdürlüğü', N'KIRK ŞEHİTLER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIRK SEHITLER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'39', N'Kırklareli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7c9b-9141-ee72a4daef99', N'40260', N'Kırşehir Vergi Dairesi Müdürlüğü', N'KIRŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIRSEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'40', N'Kırşehir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-728e-88de-0cee560e71d1', N'40261', N'Kaman Vergi Dairesi Müdürlüğü', N'KAMAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAMAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'40', N'Kırşehir', N'Kaman', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-77e8-87c2-dc07032f8451', N'40262', N'Mucur Vergi Dairesi Müdürlüğü', N'MUCUR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MUCUR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'40', N'Kırşehir', N'Mucur', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7fee-b62a-90a7a63227e4', N'40263', N'Çiçekdağı Vergi Dairesi Müdürlüğü', N'ÇİÇEKDAĞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CICEKDAGI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'40', N'Kırşehir', N'Çiçekdağı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-74bd-8460-bc175da04056', N'40264', N'Cacabey Vergi Dairesi Müdürlüğü', N'CACABEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CACABEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'40', N'Kırşehir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-796a-9032-46e4d97d54e3', N'41202', N'Uluçınar Vergi Dairesi Müdürlüğü', N'ULUÇINAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ULUCINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', N'Gebze', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bac-7074-a067-094829e9524c', N'41203', N'İlyasbey Vergi Dairesi Müdürlüğü', N'İLYASBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ILYASBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', N'Gebze', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-73fa-95dc-50e0a24a8409', N'41204', N'Gölcük Vergi Dairesi Müdürlüğü', N'GÖLCÜK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOLCUK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', N'Gölcük', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7388-9bf5-1414b4ec8a39', N'41205', N'Karamürsel Vergi Dairesi Müdürlüğü', N'KARAMÜRSEL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARAMURSEL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', N'Karamürsel', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7822-9520-c8887b6bdc22', N'41206', N'Körfez Vergi Dairesi Müdürlüğü', N'KÖRFEZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KORFEZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', N'Körfez', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7842-b6b9-5659f8f071c4', N'41207', N'Derince Vergi Dairesi Müdürlüğü', N'DERİNCE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DERINCE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', N'Derince', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7c06-9477-0738c71bdf40', N'41250', N'Kocaeli İhtisas Vergi Dairesi Müdürlüğü', N'KOCAELİ İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOCAELI IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-795b-9274-652427ece6d2', N'41252', N'Tepecik Vergi Dairesi Müdürlüğü', N'TEPECİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TEPECIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7ceb-a208-5498a4f79b47', N'41253', N'Alemdar Vergi Dairesi Müdürlüğü', N'ALEMDAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALEMDAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-785b-8eec-ca33026c8d17', N'41254', N'Gebze İhtisas Vergi Dairesi Müdürlüğü', N'GEBZE İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GEBZE IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', N'Gebze', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-71c8-993c-4ae06cb32861', N'41255', N'Kandıra Vergi Dairesi Müdürlüğü', N'KANDIRA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KANDIRA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', N'Kandıra', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7196-8375-6f5e3a4efb3a', N'41290', N'Acısu Vergi Dairesi Müdürlüğü', N'ACISU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ACISU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'41', N'Kocaeli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7dbe-a9e4-fca24751ad87', N'42201', N'Akşehir Vergi Dairesi Müdürlüğü', N'AKŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKSEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Akşehir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7ecc-ad8d-914a2dea443d', N'42202', N'Ereğli Vergi Dairesi Müdürlüğü', N'EREĞLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EREGLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Ereğli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7228-8cfd-7f46ce558f7c', N'42204', N'Beyşehir Vergi Dairesi Müdürlüğü', N'BEYŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BEYSEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Beyşehir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7ff3-93e6-a3b8ca6bf7fc', N'42205', N'Cihanbeyli Vergi Dairesi Müdürlüğü', N'CİHANBEYLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CIHANBEYLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Cihanbeyli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-79cd-844a-3d4edda9a88a', N'42206', N'Çumra Vergi Dairesi Müdürlüğü', N'ÇUMRA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CUMRA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Çumra', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7d81-a580-c8c7ebb7daf1', N'42207', N'Seydişehir Vergi Dairesi Müdürlüğü', N'SEYDİŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEYDISEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Seydişehir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7697-be66-fc9192cc3f9c', N'42208', N'Ilgın Vergi Dairesi Müdürlüğü', N'ILGIN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ILGIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Ilgın', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-76bc-a4e3-7cced8d45675', N'42209', N'Kulu Vergi Dairesi Müdürlüğü', N'KULU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KULU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Kulu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7fe9-abae-203406a2bdf3', N'42210', N'Karapınar Vergi Dairesi Müdürlüğü', N'KARAPINAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARAPINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Karapınar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7733-9a68-cfadc91372f4', N'42211', N'Kadınhanı Vergi Dairesi Müdürlüğü', N'KADINHANI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KADINHANI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Kadınhanı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7da0-8c11-c9f5f8889a3d', N'42250', N'Konya İhtisas Vergi Dairesi Müdürlüğü', N'KONYA İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KONYA IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-77f2-af37-288916c45ca2', N'42251', N'Selçuk Vergi Dairesi Müdürlüğü', N'SELÇUK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SELCUK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bad-7cf4-8f72-410b7c172057', N'42252', N'Mevlana Vergi Dairesi Müdürlüğü', N'MEVLANA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MEVLANA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-78f9-aadf-a7aa84b2177e', N'42253', N'Meram Vergi Dairesi Müdürlüğü', N'MERAM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MERAM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-74c1-a365-31884b638a25', N'42254', N'Alaaddin Vergi Dairesi Müdürlüğü', N'ALAADDİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALAADDIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-763b-bd9a-9ebc5d5cf15e', N'42255', N'Sarayönü Vergi Dairesi Müdürlüğü', N'SARAYÖNÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARAYONU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Sarayönü', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-7793-9add-b15fc5fd6abd', N'42256', N'Bozkır Vergi Dairesi Müdürlüğü', N'BOZKIR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOZKIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Bozkır', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-749c-8a36-e52400b900c7', N'42257', N'Yunak Vergi Dairesi Müdürlüğü', N'YUNAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YUNAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Yunak', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-72ab-84cd-c081d67b1a27', N'42258', N'Hüyük Vergi Dairesi Müdürlüğü', N'HÜYÜK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HUYUK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Hüyük', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-76ed-8f24-cf8740139134', N'42259', N'Altınekin Vergi Dairesi Müdürlüğü', N'ALTINEKİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALTINEKIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Altınekin', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-7973-898c-47d670a28ebb', N'42260', N'Emirgazi Vergi Dairesi Müdürlüğü', N'EMİRGAZİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EMIRGAZI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Emirgazi', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-7e76-86cc-17b524b3001c', N'42261', N'Doğanhisar Vergi Dairesi Müdürlüğü', N'DOĞANHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DOGANHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', N'Doğanhisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-771c-adf5-311063a644a2', N'42262', N'Karatay Vergi Dairesi Müdürlüğü', N'KARATAY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARATAY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'42', N'Konya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-7c37-b708-e5291448e3a6', N'43201', N'30 Ağustos Vergi Dairesi Müdürlüğü', N'30 AĞUSTOS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'30 AGUSTOS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'43', N'Kütahya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-730a-b0d6-e9ba56538363', N'43260', N'Gediz Vergi Dairesi Müdürlüğü', N'GEDİZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GEDIZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'43', N'Kütahya', N'Gediz', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-791a-9eae-07c9bbf28539', N'43261', N'Simav Vergi Dairesi Müdürlüğü', N'SİMAV VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SIMAV VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'43', N'Kütahya', N'Simav', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-7de6-ba96-4cd7a8fe57c3', N'43262', N'Tavşanlı Vergi Dairesi Müdürlüğü', N'TAVŞANLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TAVSANLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'43', N'Kütahya', N'Tavşanlı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-7da2-bd59-3743169cac32', N'43263', N'Emet Vergi Dairesi Müdürlüğü', N'EMET VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EMET VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'43', N'Kütahya', N'Emet', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-795c-a44f-705004351f41', N'43264', N'Altıntaş Vergi Dairesi Müdürlüğü', N'ALTINTAŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALTINTAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'43', N'Kütahya', N'Altıntaş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-7717-b7f8-d1694006d711', N'43265', N'Domaniç Vergi Dairesi Müdürlüğü', N'DOMANİÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DOMANIC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'43', N'Kütahya', N'Domaniç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-79af-b419-b7bd9a795717', N'43266', N'Hisarcık Vergi Dairesi Müdürlüğü', N'HİSARCIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HISARCIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'43', N'Kütahya', N'Hisarcık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-71b1-8066-6b481ad39ea1', N'43267', N'Çaltepe Vergi Dairesi Müdürlüğü', N'ÇALTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CALTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'43', N'Kütahya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-7bb9-8a72-83ed3223a12f', N'43280', N'Çinili Vergi Dairesi Müdürlüğü', N'ÇİNİLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CINILI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'43', N'Kütahya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bae-7223-8209-2ad9f8ac0af5', N'44251', N'Fırat Vergi Dairesi Müdürlüğü', N'FIRAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'FIRAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'44', N'Malatya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7622-9bf2-98ee208ce294', N'44252', N'Beydağı Vergi Dairesi Müdürlüğü', N'BEYDAĞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BEYDAGI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'44', N'Malatya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-72ee-9626-ada21f5e2a97', N'44253', N'Doğanşehir Vergi Dairesi Müdürlüğü', N'DOĞANŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DOGANSEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'44', N'Malatya', N'Doğanşehir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7d68-87cb-aaaef5aa71d1', N'44254', N'Darende Vergi Dairesi Müdürlüğü', N'DARENDE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DARENDE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'44', N'Malatya', N'Darende', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7161-bb95-2209476d5849', N'44255', N'Akçadağ Vergi Dairesi Müdürlüğü', N'AKÇADAĞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKCADAG VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'44', N'Malatya', N'Akçadağ', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7a63-98f4-01c65b43efb6', N'44256', N'Arapgir Vergi Dairesi Müdürlüğü', N'ARAPGİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARAPGIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'44', N'Malatya', N'Arapgir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7014-b7b5-fc7d5a688921', N'44257', N'Hekimhan Vergi Dairesi Müdürlüğü', N'HEKİMHAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HEKIMHAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'44', N'Malatya', N'Hekimhan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-73d4-bbee-66a331ed471b', N'44258', N'Battalgazi Vergi Dairesi Müdürlüğü', N'BATTALGAZİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BATTALGAZI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'44', N'Malatya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7317-8bbf-43bad57144ce', N'45201', N'Akhisar Vergi Dairesi Müdürlüğü', N'AKHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Akhisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7e99-9c80-ffac33c70c18', N'45202', N'Alaşehir Vergi Dairesi Müdürlüğü', N'ALAŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALASEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Alaşehir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-71cb-b294-5d1b8e671be6', N'45203', N'Demirci Vergi Dairesi Müdürlüğü', N'DEMİRCİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DEMIRCI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Demirci', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7631-afb9-cf6fa6f6db85', N'45204', N'Kırkağaç Vergi Dairesi Müdürlüğü', N'KIRKAĞAÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIRKAGAC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Kırkağaç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7a2d-9103-7a099c18936c', N'45205', N'Salihli Adil Oral Vergi Dairesi Müdürlüğü', N'SALİHLİ ADİL ORAL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SALIHLI ADIL ORAL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Salihli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7a4b-9383-803d44fbe906', N'45206', N'Sarıgöl Vergi Dairesi Müdürlüğü', N'SARIGÖL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARIGOL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Sarıgöl', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-74b6-97e8-0f49b627658a', N'45207', N'Saruhanlı Vergi Dairesi Müdürlüğü', N'SARUHANLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARUHANLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Saruhanlı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-797c-bcb1-ffb30c52bb90', N'45208', N'Soma Vergi Dairesi Müdürlüğü', N'SOMA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SOMA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Soma', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-795a-9162-ea88938de700', N'45209', N'Turgutlu Vergi Dairesi Müdürlüğü', N'TURGUTLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TURGUTLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Turgutlu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7e47-9c81-72c77cc0d12d', N'45210', N'Gördes Vergi Dairesi Müdürlüğü', N'GÖRDES VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GORDES VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Gördes', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-76f5-a3cb-550238d0f93a', N'45211', N'Kula Vergi Dairesi Müdürlüğü', N'KULA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KULA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Kula', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7fb3-9e88-7e3f077334af', N'45250', N'Manisa İhtisas Vergi Dairesi Müdürlüğü', N'MANİSA İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MANISA IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-767a-81a3-43b4104f6357', N'45251', N'Şehit Cihan Güneş Vergi Dairesi Müdürlüğü', N'ŞEHİT CİHAN GÜNEŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEHIT CIHAN GUNES VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7681-9cc1-f39d4fc21e58', N'45252', N'Mesir Vergi Dairesi Müdürlüğü', N'MESİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MESIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-7308-a6b9-4d55403d2849', N'45253', N'Ahmetli Vergi Dairesi Müdürlüğü', N'AHMETLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AHMETLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Ahmetli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2baf-766a-9164-4631aa58b75c', N'45254', N'Gölmarmara Vergi Dairesi Müdürlüğü', N'GÖLMARMARA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOLMARMARA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Gölmarmara', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-729a-aa67-209626bc5100', N'45255', N'Selendi Vergi Dairesi Müdürlüğü', N'SELENDİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SELENDI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Selendi', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-7eae-b7d6-b1070b3bc35b', N'45256', N'Köprübaşı Vergi Dairesi Müdürlüğü', N'KÖPRÜBAŞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOPRUBASI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'45', N'Manisa', N'Köprübaşı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-7964-a015-e99f392c699f', N'46201', N'Aslanbey Vergi Dairesi Müdürlüğü', N'ASLANBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ASLANBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'46', N'Kahramanmaraş', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-7edf-bb54-efc69a5cd977', N'46260', N'Elbistan Vergi Dairesi Müdürlüğü', N'ELBİSTAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ELBISTAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'46', N'Kahramanmaraş', N'Elbistan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-7144-b51e-191f47216fc8', N'46261', N'Afşin Vergi Dairesi Müdürlüğü', N'AFŞİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AFSIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'46', N'Kahramanmaraş', N'Afşin', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-71ef-a8d9-779e9171d6fd', N'46262', N'Pazarcık Vergi Dairesi Müdürlüğü', N'PAZARCIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PAZARCIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'46', N'Kahramanmaraş', N'Pazarcık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-73ec-88d4-086855e69c29', N'46263', N'Andırın Vergi Dairesi Müdürlüğü', N'ANDIRIN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ANDIRIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'46', N'Kahramanmaraş', N'Andırın', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-7a4c-957a-104e5466b852', N'46264', N'Göksun Vergi Dairesi Müdürlüğü', N'GÖKSUN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOKSUN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'46', N'Kahramanmaraş', N'Göksun', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-7053-b302-0d1eb8d0a467', N'46265', N'Türkoğlu Vergi Dairesi Müdürlüğü', N'TÜRKOĞLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TURKOGLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'46', N'Kahramanmaraş', N'Türkoğlu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-757a-a31d-dab50cbf686b', N'46266', N'Çağlayancerit Vergi Dairesi Müdürlüğü', N'ÇAĞLAYANCERİT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAGLAYANCERIT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'46', N'Kahramanmaraş', N'Çağlayancerit', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-760e-91b6-b2d0f66ccbe0', N'46267', N'Nurhak Vergi Dairesi Müdürlüğü', N'NURHAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NURHAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'46', N'Kahramanmaraş', N'Nurhak', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-7da6-af44-ffa8bb2f75f4', N'46280', N'Aksu Vergi Dairesi Müdürlüğü', N'AKSU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKSU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'46', N'Kahramanmaraş', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-788b-95ff-a681b450bf71', N'47260', N'Mardin Vergi Dairesi Müdürlüğü', N'MARDİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MARDIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'47', N'Mardin', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-7635-a417-65d301145b50', N'47261', N'Kızıltepe Vergi Dairesi Müdürlüğü', N'KIZILTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIZILTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'47', N'Mardin', N'Kızıltepe', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-7e15-bc94-dc2b0daaa617', N'47262', N'Nusaybin Vergi Dairesi Müdürlüğü', N'NUSAYBİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NUSAYBIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'47', N'Mardin', N'Nusaybin', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-77b3-a94c-02b21c0174c1', N'47263', N'Midyat Vergi Dairesi Müdürlüğü', N'MİDYAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MIDYAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'47', N'Mardin', N'Midyat', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-772a-a18e-7df55a58fece', N'47264', N'Derik Vergi Dairesi Müdürlüğü', N'DERİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DERIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'47', N'Mardin', N'Derik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb0-7c58-8af1-34e41ff6af39', N'47265', N'Mazıdağı Vergi Dairesi Müdürlüğü', N'MAZIDAĞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MAZIDAGI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'47', N'Mardin', N'Mazıdağı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-76dd-b7a3-a865c2671ed2', N'47266', N'Ömerli Vergi Dairesi Müdürlüğü', N'ÖMERLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'OMERLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'47', N'Mardin', N'Ömerli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-768a-81a9-3a06d3049265', N'47268', N'Savur Vergi Dairesi Müdürlüğü', N'SAVUR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SAVUR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'47', N'Mardin', N'Savur', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7fc5-a12f-cf2e5f4eedd8', N'47269', N'Dargeçit Vergi Dairesi Müdürlüğü', N'DARGEÇİT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DARGECIT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'47', N'Mardin', N'Dargeçit', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7d63-9133-b6efce5dd3ea', N'48260', N'Muğla Vergi Dairesi Müdürlüğü', N'MUĞLA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MUGLA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7d39-9ecc-40fede60c720', N'48261', N'Bodrum Vergi Dairesi Müdürlüğü', N'BODRUM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BODRUM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Bodrum', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-71c5-a543-83fd2294e524', N'48262', N'Fethiye Vergi Dairesi Müdürlüğü', N'FETHİYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'FETHIYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Fethiye', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7c27-aae8-4d6a252381c6', N'48263', N'Köyceğiz Vergi Dairesi Müdürlüğü', N'KÖYCEĞİZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOYCEGIZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Köyceğiz', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-75a3-a39d-b394cbcc3a7e', N'48264', N'Milas Vergi Dairesi Müdürlüğü', N'MİLAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MILAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Milas', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-71d3-9273-f20cd1b2a2cd', N'48265', N'Marmaris Vergi Dairesi Müdürlüğü', N'MARMARİS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MARMARIS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Marmaris', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7751-a222-1000a5fc4294', N'48266', N'Yatağan Vergi Dairesi Müdürlüğü', N'YATAĞAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YATAGAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Yatağan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7fdb-a369-ab7579002d76', N'48267', N'Ortaca Vergi Dairesi Müdürlüğü', N'ORTACA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ORTACA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Ortaca', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-716c-9e2a-4864df8acf19', N'48268', N'Datça Vergi Dairesi Müdürlüğü', N'DATÇA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DATCA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Datça', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7d0a-bbbd-b1a3bdd8b3c0', N'48269', N'Dalaman Vergi Dairesi Müdürlüğü', N'DALAMAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DALAMAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Dalaman', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-72f3-88a5-7b25b903b67b', N'48270', N'Seydikemer Vergi Dairesi Müdürlüğü', N'SEYDİKEMER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEYDIKEMER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Seydikemer', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7ce9-a14c-123ec1f6d153', N'48271', N'Ula Vergi Dairesi Müdürlüğü', N'ULA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ULA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Ula', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-70af-9d8d-a5cdb15c3ca1', N'48272', N'Kavaklıdere Vergi Dairesi Müdürlüğü', N'KAVAKLIDERE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAVAKLIDERE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'48', N'Muğla', N'Kavaklıdere', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7187-9d01-6d6058b15de0', N'49260', N'Muş Vergi Dairesi Müdürlüğü', N'MUŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MUS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'49', N'Muş', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7521-9653-e653b35adf85', N'49261', N'Bulanık Vergi Dairesi Müdürlüğü', N'BULANIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BULANIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'49', N'Muş', N'Bulanık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-77de-a675-2c4073bd9d7c', N'49262', N'Malazgirt Vergi Dairesi Müdürlüğü', N'MALAZGİRT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MALAZGIRT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'49', N'Muş', N'Malazgirt', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-7e66-91cc-ba7af58d8677', N'49263', N'Varto Vergi Dairesi Müdürlüğü', N'VARTO VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'VARTO VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'49', N'Muş', N'Varto', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb1-779e-b17e-f1be8fb7ab93', N'49264', N'Hasköy Vergi Dairesi Müdürlüğü', N'HASKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HASKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'49', N'Muş', N'Hasköy', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-792c-adb2-22da41b44667', N'49265', N'Korkut Vergi Dairesi Müdürlüğü', N'KORKUT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KORKUT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'49', N'Muş', N'Korkut', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-70f7-afe9-a03296df0c6a', N'50260', N'Nevşehir Vergi Dairesi Müdürlüğü', N'NEVŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NEVSEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'50', N'Nevşehir', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-745e-969f-24a1a6fd27f4', N'50261', N'Ürgüp Vergi Dairesi Müdürlüğü', N'ÜRGÜP VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'URGUP VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'50', N'Nevşehir', N'Ürgüp', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7d04-9ede-35d90d3618f1', N'50262', N'Derinkuyu Vergi Dairesi Müdürlüğü', N'DERİNKUYU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DERINKUYU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'50', N'Nevşehir', N'Derinkuyu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7e4f-81c2-4275a5fe20a2', N'50263', N'Avanos Vergi Dairesi Müdürlüğü', N'AVANOS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AVANOS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'50', N'Nevşehir', N'Avanos', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7ca6-91fe-8dad15d1f724', N'50264', N'Gülşehir Vergi Dairesi Müdürlüğü', N'GÜLŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GULSEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'50', N'Nevşehir', N'Gülşehir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7338-a557-7f5353b58ed7', N'50265', N'Hacıbektaş Vergi Dairesi Müdürlüğü', N'HACIBEKTAŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HACIBEKTAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'50', N'Nevşehir', N'Hacıbektaş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7333-a9d1-c7e102b274ff', N'50266', N'Acıgöl Vergi Dairesi Müdürlüğü', N'ACIGÖL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ACIGOL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'50', N'Nevşehir', N'Acıgöl', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7c69-b4e1-678f1e5fda96', N'50267', N'Kozaklı Vergi Dairesi Müdürlüğü', N'KOZAKLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOZAKLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'50', N'Nevşehir', N'Kozaklı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7c51-ae77-54a250d78c57', N'51260', N'Niğde Vergi Dairesi Müdürlüğü', N'NİĞDE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NIGDE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'51', N'Niğde', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7eb4-95ba-ff875e616d6a', N'51262', N'Bor Vergi Dairesi Müdürlüğü', N'BOR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'51', N'Niğde', N'Bor', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7ccb-9528-bbb1c7dd8cd8', N'51263', N'Ulukışla Vergi Dairesi Müdürlüğü', N'ULUKIŞLA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ULUKISLA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'51', N'Niğde', N'Ulukışla', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-769d-a9ca-a12911a9000a', N'51264', N'Çiftlik Vergi Dairesi Müdürlüğü', N'ÇİFTLİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CIFTLIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'51', N'Niğde', N'Çiftlik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7666-bc00-27459cf29996', N'51265', N'Altunhisar Vergi Dairesi Müdürlüğü', N'ALTUNHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALTUNHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'51', N'Niğde', N'Altunhisar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7263-9231-389e2083d251', N'51266', N'Çamardı Vergi Dairesi Müdürlüğü', N'ÇAMARDI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAMARDI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'51', N'Niğde', N'Çamardı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-763c-ba21-9c1137fc68e3', N'52201', N'Boztepe Vergi Dairesi Müdürlüğü', N'BOZTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOZTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7c76-b67a-8cd53b673141', N'52260', N'Köprübaşı Vergi Dairesi Müdürlüğü', N'KÖPRÜBAŞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOPRUBASI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-71e3-800e-4b783ba1147e', N'52261', N'Fatsa Vergi Dairesi Müdürlüğü', N'FATSA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'FATSA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Fatsa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-769d-9a4b-1619c5e9df01', N'52262', N'Ünye Vergi Dairesi Müdürlüğü', N'ÜNYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'UNYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Ünye', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb2-7791-9787-b04a99ee1842', N'52263', N'Gölköy Vergi Dairesi Müdürlüğü', N'GÖLKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOLKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Gölköy', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7c21-a6bd-e85dfdb9226e', N'52264', N'Aybastı Vergi Dairesi Müdürlüğü', N'AYBASTI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AYBASTI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Aybastı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-755c-838d-2b87c50286d7', N'52265', N'Korgan Vergi Dairesi Müdürlüğü', N'KORGAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KORGAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Korgan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-79ad-8f94-5f69ffca0ac9', N'52266', N'Kumru Vergi Dairesi Müdürlüğü', N'KUMRU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KUMRU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Kumru', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7593-bd81-8a779b83f48c', N'52267', N'Perşembe Vergi Dairesi Müdürlüğü', N'PERŞEMBE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PERSEMBE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Perşembe', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7988-a8c7-576bbf2c90e2', N'52268', N'Akkuş Vergi Dairesi Müdürlüğü', N'AKKUŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKKUS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Akkuş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7c19-940a-d4385d680593', N'52269', N'Çatalpınar Vergi Dairesi Müdürlüğü', N'ÇATALPINAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CATALPINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Çatalpınar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-772f-9e6e-d5ed4221506b', N'52270', N'Ulubey Vergi Dairesi Müdürlüğü', N'ULUBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ULUBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Ulubey', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-71c1-b954-4c59ec82c622', N'52271', N'Gürgentepe Vergi Dairesi Müdürlüğü', N'GÜRGENTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GURGENTEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Gürgentepe', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7a89-883d-fc3e894ccaa3', N'52272', N'Çaybaşı Vergi Dairesi Müdürlüğü', N'ÇAYBAŞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAYBASI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Çaybaşı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7fab-adba-30f9d2c18e91', N'52273', N'Kabataş Vergi Dairesi Müdürlüğü', N'KABATAŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KABATAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', N'Kabataş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7c70-87b5-50dbf5ae45a6', N'52274', N'Altınordu Vergi Dairesi Müdürlüğü', N'ALTINORDU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALTINORDU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'52', N'Ordu', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7437-99f2-592335198ccd', N'53201', N'Kaçkar Vergi Dairesi Müdürlüğü', N'KAÇKAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KACKAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'53', N'Rize', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7a51-8259-077cb801eb44', N'53260', N'Yeşilçay Vergi Dairesi Müdürlüğü', N'YEŞİLÇAY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YESILCAY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'53', N'Rize', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-71dc-baf8-5e3740f22a6c', N'53261', N'Çayeli Vergi Dairesi Müdürlüğü', N'ÇAYELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAYELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'53', N'Rize', N'Çayeli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-79c0-81a0-23a925afe0fa', N'53262', N'Pazar Vergi Dairesi Müdürlüğü', N'PAZAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PAZAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'53', N'Rize', N'Pazar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7066-b871-45f81e7db654', N'53263', N'Ardeşen Vergi Dairesi Müdürlüğü', N'ARDEŞEN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARDESEN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'53', N'Rize', N'Ardeşen', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-75d2-b6e5-331ef1c4acb3', N'53264', N'Fındıklı Vergi Dairesi Müdürlüğü', N'FINDIKLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'FINDIKLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'53', N'Rize', N'Fındıklı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7a02-af01-6a5e62959cf6', N'53265', N'Çamlıhemşin Vergi Dairesi Müdürlüğü', N'ÇAMLIHEMŞİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAMLIHEMSIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'53', N'Rize', N'Çamlıhemşin', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-770a-be42-8c58a944dc92', N'53266', N'Rize Vergi Dairesi Müdürlüğü', N'RİZE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'RIZE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'53', N'Rize', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-76d2-add7-72edef680e92', N'54201', N'Akyazı Vergi Dairesi Müdürlüğü', N'AKYAZI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKYAZI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', N'Akyazı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7a35-b764-069e245b76ab', N'54202', N'Geyve Vergi Dairesi Müdürlüğü', N'GEYVE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GEYVE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', N'Geyve', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-77b6-abbb-109baf957764', N'54203', N'Hendek Vergi Dairesi Müdürlüğü', N'HENDEK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HENDEK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', N'Hendek', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-79f0-a456-925de285a584', N'54204', N'Karasu Vergi Dairesi Müdürlüğü', N'KARASU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARASU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', N'Karasu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-70f9-8139-6145003acdad', N'54250', N'Sakarya İhtisas Vergi Dairesi Müdürlüğü', N'SAKARYA İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SAKARYA IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb3-7434-86b5-8a4daa93f866', N'54251', N'Gümrükönü Vergi Dairesi Müdürlüğü', N'GÜMRÜKÖNÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GUMRUKONU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-7e5f-8dc8-529447bcc2de', N'54252', N'Ali Fuat Cebesoy Vergi Dairesi Müdürlüğü', N'ALİ FUAT CEBESOY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALI FUAT CEBESOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-76c8-afdd-1888599050c4', N'54253', N'Sapanca Vergi Dairesi Müdürlüğü', N'SAPANCA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SAPANCA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', N'Sapanca', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-77cf-8273-26a8f0d0dbc5', N'54254', N'Pamukova Vergi Dairesi Müdürlüğü', N'PAMUKOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PAMUKOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', N'Pamukova', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-707e-831d-1a1ff7fbb255', N'54255', N'Kaynarca Vergi Dairesi Müdürlüğü', N'KAYNARCA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAYNARCA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', N'Kaynarca', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-7965-b23c-b7b3db27974a', N'54256', N'Kocaali Vergi Dairesi Müdürlüğü', N'KOCAALİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOCAALI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', N'Kocaali', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-744e-9c6b-c86bf3c81e6d', N'54257', N'Karapürçek Vergi Dairesi Müdürlüğü', N'KARAPÜRÇEK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARAPURCEK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'54', N'Sakarya', N'Karapürçek', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-791d-baa7-f54812673383', N'55202', N'Bafra Vergi Dairesi Müdürlüğü', N'BAFRA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BAFRA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Bafra', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-7f94-a9fc-03c17e12549b', N'55203', N'Çarşamba Vergi Dairesi Müdürlüğü', N'ÇARŞAMBA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CARSAMBA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Çarşamba', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-74af-8b95-f64642de583f', N'55204', N'Terme Vergi Dairesi Müdürlüğü', N'TERME VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TERME VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Terme', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-78e8-b36b-bce28e394903', N'55205', N'Havza Vergi Dairesi Müdürlüğü', N'HAVZA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HAVZA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Havza', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-74dd-9ef8-09942bec1cf5', N'55251', N'19 Mayıs Vergi Dairesi Müdürlüğü', N'19 MAYIS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'19 MAYIS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-7328-9b82-094e47f48d98', N'55252', N'Gaziler Vergi Dairesi Müdürlüğü', N'GAZİLER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GAZILER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-789c-98bb-90e610c6f7f1', N'55253', N'Kavak Vergi Dairesi Müdürlüğü', N'KAVAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAVAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Kavak', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-7cbe-b381-57227495ba9f', N'55254', N'19 Mayıs Ballıca Vergi Dairesi Müdürlüğü', N'19 MAYIS BALLICA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'19 MAYIS BALLICA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'19 Mayıs', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-7d69-84bf-7320070feb8a', N'55255', N'Salıpazarı Vergi Dairesi Müdürlüğü', N'SALIPAZARI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SALIPAZARI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Salıpazarı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-7dc7-aa7d-d1678379c9f5', N'55256', N'Alaçam Vergi Dairesi Müdürlüğü', N'ALAÇAM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALACAM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Alaçam', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb4-722c-b1bb-85c9c1f54ec1', N'55257', N'Ladik Vergi Dairesi Müdürlüğü', N'LADİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'LADIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Ladik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-71ec-a624-fb36e408770b', N'55258', N'Asarcık Vergi Dairesi Müdürlüğü', N'ASARCIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ASARCIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Asarcık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-789a-bbde-f6305059f78d', N'55259', N'Yakakent Vergi Dairesi Müdürlüğü', N'YAKAKENT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YAKAKENT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Yakakent', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-7ac6-8f97-a7ca9e811429', N'55290', N'Zafer Vergi Dairesi Müdürlüğü', N'ZAFER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ZAFER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-7277-8b16-c79e7ba9aa8d', N'55291', N'Vezirköprü Vergi Dairesi Müdürlüğü', N'VEZİRKÖPRÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'VEZIRKOPRU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'55', N'Samsun', N'Vezirköprü', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-71a6-9829-551b80cab5ab', N'56260', N'Siirt Vergi Dairesi Müdürlüğü', N'SİİRT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SIIRT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'56', N'Siirt', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-705d-8843-396e1f088af6', N'56261', N'Kurtalan Vergi Dairesi Müdürlüğü', N'KURTALAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KURTALAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'56', N'Siirt', N'Kurtalan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-7229-ac5c-1402dbd47bef', N'56262', N'Baykan Vergi Dairesi Müdürlüğü', N'BAYKAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BAYKAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'56', N'Siirt', N'Baykan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-7393-ac72-b2f8654d9104', N'56263', N'Deliklitaş Vergi Dairesi Müdürlüğü', N'DELİKLİTAŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DELIKLITAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'56', N'Siirt', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-7c59-be75-1893518ba117', N'57260', N'Sinop Vergi Dairesi Müdürlüğü', N'SİNOP VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SINOP VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'57', N'Sinop', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-742b-8706-1c14faa04f28', N'57261', N'Boyabat Vergi Dairesi Müdürlüğü', N'BOYABAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOYABAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'57', N'Sinop', N'Boyabat', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb5-7686-9eeb-e2ba94736650', N'57262', N'Gerze Vergi Dairesi Müdürlüğü', N'GERZE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GERZE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'57', N'Sinop', N'Gerze', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb6-7125-865a-fd59a0783dfe', N'57263', N'Ayancık Vergi Dairesi Müdürlüğü', N'AYANCIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AYANCIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'57', N'Sinop', N'Ayancık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb6-7b57-a407-88e503f6b560', N'57264', N'Türkeli Vergi Dairesi Müdürlüğü', N'TÜRKELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TURKELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'57', N'Sinop', N'Türkeli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb6-7b9e-98ca-9dc401cb7280', N'57265', N'Durağan Vergi Dairesi Müdürlüğü', N'DURAĞAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DURAGAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'57', N'Sinop', N'Durağan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb6-7296-b509-4b5937459b78', N'57266', N'Erfelek Vergi Dairesi Müdürlüğü', N'ERFELEK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERFELEK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'57', N'Sinop', N'Erfelek', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb6-75a9-a189-36ba981ac56c', N'58201', N'Kale Vergi Dairesi Müdürlüğü', N'KALE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KALE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb6-7e40-b472-9e9c6f482f34', N'58260', N'Şarkışla Vergi Dairesi Müdürlüğü', N'ŞARKIŞLA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARKISLA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', N'Şarkışla', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb6-7fb5-aa71-8aab5f921f55', N'58261', N'Suşehri Vergi Dairesi Müdürlüğü', N'SUŞEHRİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SUSEHRI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', N'Suşehri', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb6-78c1-b41d-d797c3c0be03', N'58262', N'Yıldızeli Vergi Dairesi Müdürlüğü', N'YILDIZELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YILDIZELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', N'Yıldızeli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb6-7726-ad39-f99567ff66bb', N'58263', N'Kangal Vergi Dairesi Müdürlüğü', N'KANGAL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KANGAL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', N'Kangal', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-73ce-90de-3e5eded89973', N'58264', N'Zara Vergi Dairesi Müdürlüğü', N'ZARA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ZARA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', N'Zara', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-704b-b877-48ebd8304ba5', N'58265', N'Gemerek Vergi Dairesi Müdürlüğü', N'GEMEREK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GEMEREK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', N'Gemerek', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-7e01-b991-bbf31408f135', N'58266', N'Gürün Vergi Dairesi Müdürlüğü', N'GÜRÜN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GURUN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', N'Gürün', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-7642-b0ea-430e522e50aa', N'58267', N'Divriği Vergi Dairesi Müdürlüğü', N'DİVRİĞİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DIVRIGI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', N'Divriği', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-7811-abd1-c31cc784f96b', N'58268', N'4 Eylül Vergi Dairesi Müdürlüğü', N'4 EYLÜL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'4 EYLUL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-7f8b-997a-bf11f71b45ba', N'58280', N'Site Vergi Dairesi Müdürlüğü', N'SİTE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SITE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'58', N'Sivas', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-7782-9d8a-eb9d67e7162b', N'59201', N'Süleymanpaşa Vergi Dairesi Müdürlüğü', N'SÜLEYMANPAŞA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SULEYMANPASA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-70eb-8794-81d6bef0df56', N'59250', N'Çorlu İhtisas Vergi Dairesi Müdürlüğü', N'ÇORLU İHTİSAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CORLU IHTISAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', N'Çorlu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-71bd-906a-a32e5fdfdea0', N'59260', N'Namık Kemal Vergi Dairesi Müdürlüğü', N'NAMIK KEMAL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NAMIK KEMAL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-79f3-b414-36532d798aee', N'59261', N'Çerkezköy Vergi Dairesi Müdürlüğü', N'ÇERKEZKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CERKEZKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', N'Çerkezköy', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb7-7ddd-9684-f5372679f8c4', N'59262', N'Çorlu Vergi Dairesi Müdürlüğü', N'ÇORLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CORLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', N'Çorlu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-7fb5-9563-507f346bc857', N'59263', N'Hayrabolu Vergi Dairesi Müdürlüğü', N'HAYRABOLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HAYRABOLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', N'Hayrabolu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-7060-b24d-689c405a446c', N'59264', N'Malkara Vergi Dairesi Müdürlüğü', N'MALKARA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MALKARA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', N'Malkara', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-788d-ac9c-06f592c63db7', N'59265', N'Muratlı Vergi Dairesi Müdürlüğü', N'MURATLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MURATLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', N'Muratlı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-7255-8354-1f05999e673b', N'59266', N'Şarköy Vergi Dairesi Müdürlüğü', N'ŞARKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', N'Şarköy', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-704e-8977-cb5069414f53', N'59267', N'Kapaklı Vergi Dairesi Müdürlüğü', N'KAPAKLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAPAKLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', N'Kapaklı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-7217-9de4-bd70052f1f05', N'59268', N'Saray Vergi Dairesi Müdürlüğü', N'SARAY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARAY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', N'Saray', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-71f1-90ac-4e0bab39ad14', N'59269', N'Marmaraereğlisi Vergi Dairesi Müdürlüğü', N'MARMARAEREĞLİSİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MARMARAEREGLISI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'59', N'Tekirdağ', N'Marmaraereğlisi', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-7f3a-b579-60953eea9c4e', N'60260', N'Tokat Vergi Dairesi Müdürlüğü', N'TOKAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TOKAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'60', N'Tokat', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-73e2-bbd7-e574c5faef2a', N'60261', N'Erbaa Vergi Dairesi Müdürlüğü', N'ERBAA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERBAA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'60', N'Tokat', N'Erbaa', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-7b9c-8c69-03abc05c2923', N'60262', N'Niksar Vergi Dairesi Müdürlüğü', N'NİKSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'NIKSAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'60', N'Tokat', N'Niksar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-72b3-a596-28d3f570eccf', N'60263', N'Turhal Vergi Dairesi Müdürlüğü', N'TURHAL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TURHAL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'60', N'Tokat', N'Turhal', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-7cdd-816f-dbd40f438068', N'60264', N'Zile Vergi Dairesi Müdürlüğü', N'ZİLE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ZILE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'60', N'Tokat', N'Zile', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-7b2e-868e-9002422feae3', N'60265', N'Reşadiye Vergi Dairesi Müdürlüğü', N'REŞADİYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'RESADIYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'60', N'Tokat', N'Reşadiye', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-74a2-bb8f-6deb7e7c4e35', N'60266', N'Almus Vergi Dairesi Müdürlüğü', N'ALMUS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALMUS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'60', N'Tokat', N'Almus', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb8-7f17-8f38-a492a38e8045', N'60267', N'Pazar Vergi Dairesi Müdürlüğü', N'PAZAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'PAZAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'60', N'Tokat', N'Pazar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-7fc7-8953-26434e596368', N'60268', N'Topçam Vergi Dairesi Müdürlüğü', N'TOPÇAM VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TOPCAM VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'60', N'Tokat', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-7bc4-910d-824af0cc2642', N'61201', N'Hızırbey Vergi Dairesi Müdürlüğü', N'HIZIRBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HIZIRBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-7557-9b99-6a1b66b0babb', N'61260', N'Akçaabat Vergi Dairesi Müdürlüğü', N'AKÇAABAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKCAABAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Akçaabat', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-703e-916c-5d80d0a02266', N'61261', N'Of Vergi Dairesi Müdürlüğü', N'OF VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'OF VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Of', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-7f2e-bf7b-3468c22441f7', N'61262', N'Vakfıkebir Vergi Dairesi Müdürlüğü', N'VAKFIKEBİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'VAKFIKEBIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Vakfıkebir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-7a25-8341-1012a128c974', N'61280', N'Karadeniz Vergi Dairesi Müdürlüğü', N'KARADENİZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARADENIZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-7387-8dde-59971d10239f', N'61281', N'Araklı Vergi Dairesi Müdürlüğü', N'ARAKLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARAKLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Araklı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-7b2b-8d91-3166d145a95d', N'61282', N'Yomra Vergi Dairesi Müdürlüğü', N'YOMRA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YOMRA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Yomra', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-796d-83ff-cd914a654538', N'61283', N'Sürmene Vergi Dairesi Müdürlüğü', N'SÜRMENE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SURMENE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Sürmene', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-7aec-b932-54834bd3dca4', N'61284', N'Arsin Vergi Dairesi Müdürlüğü', N'ARSİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARSIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Arsin', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bb9-7ea0-bb39-bb6b5990ecea', N'61285', N'Çaykara Vergi Dairesi Müdürlüğü', N'ÇAYKARA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAYKARA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Çaykara', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-7616-8814-52156d6f18e2', N'61286', N'Maçka Vergi Dairesi Müdürlüğü', N'MAÇKA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MACKA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Maçka', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-7c39-a5a7-36c3899aada7', N'61287', N'Beşikdüzü Vergi Dairesi Müdürlüğü', N'BEŞİKDÜZÜ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BESIKDUZU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Beşikdüzü', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-7797-a9fc-26659edbef97', N'61288', N'Çarşıbaşı Vergi Dairesi Müdürlüğü', N'ÇARŞIBAŞI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CARSIBASI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Çarşıbaşı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-7f23-96bc-76906f24526b', N'61289', N'Tonya Vergi Dairesi Müdürlüğü', N'TONYA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TONYA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Tonya', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-7aa1-8630-ab6dbe1d280f', N'61290', N'Şalpazarı Vergi Dairesi Müdürlüğü', N'ŞALPAZARI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SALPAZARI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Şalpazarı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-7797-a6bb-de00459ccaac', N'61291', N'Düzköy Vergi Dairesi Müdürlüğü', N'DÜZKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DUZKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', N'Düzköy', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-7f36-8dc7-836e0cbb3697', N'61292', N'Ortahisar Vergi Dairesi Müdürlüğü', N'ORTAHİSAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ORTAHISAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'61', N'Trabzon', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-7c75-b3c3-cce6918ecb8d', N'62260', N'Tunceli Vergi Dairesi Müdürlüğü', N'TUNCELİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TUNCELI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'62', N'Tunceli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-732b-90de-dd188b1b6495', N'62261', N'Munzur Vergi Dairesi Müdürlüğü', N'MUNZUR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MUNZUR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'62', N'Tunceli', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-7a14-a1c5-918313197f79', N'63201', N'Şehitlik Vergi Dairesi Müdürlüğü', N'ŞEHİTLİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEHITLIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-7f2b-93c5-7c85aea2ad21', N'63260', N'Siverek Vergi Dairesi Müdürlüğü', N'SİVEREK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SIVEREK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', N'Siverek', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bba-70bf-b36e-b02af9f309a6', N'63261', N'Viranşehir Vergi Dairesi Müdürlüğü', N'VİRANŞEHİR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'VIRANSEHIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', N'Viranşehir', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7106-8a67-27c391048e6d', N'63262', N'Birecik Vergi Dairesi Müdürlüğü', N'BİRECİK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BIRECIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', N'Birecik', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7531-9354-2d7f0e0a3968', N'63263', N'Suruç Vergi Dairesi Müdürlüğü', N'SURUÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SURUC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', N'Suruç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7108-ac4c-447564b2fb99', N'63280', N'Topçu Meydanı Vergi Dairesi Müdürlüğü', N'TOPÇU MEYDANI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TOPCU MEYDANI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-767f-bd69-aef21690e0ec', N'63281', N'Göbeklitepe Vergi Dairesi Müdürlüğü', N'GÖBEKLİTEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOBEKLITEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7e4a-9c8b-3aec7234b94c', N'63282', N'Ceylanpınar Vergi Dairesi Müdürlüğü', N'CEYLANPINAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CEYLANPINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', N'Ceylanpınar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-71a8-bac7-d3056bc74e44', N'63283', N'Akçakale Vergi Dairesi Müdürlüğü', N'AKÇAKALE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKCAKALE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', N'Akçakale', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7cd9-84d1-e013624dc4a1', N'63284', N'Hilvan Vergi Dairesi Müdürlüğü', N'HİLVAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HILVAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', N'Hilvan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-78e9-b5dc-72790acab1a8', N'63285', N'Bozova Vergi Dairesi Müdürlüğü', N'BOZOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOZOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', N'Bozova', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7b2b-bb91-e146492dbef5', N'63286', N'Halfeti Vergi Dairesi Müdürlüğü', N'HALFETİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HALFETI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', N'Halfeti', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7d2e-b6b3-4dcbc1683993', N'63287', N'Harran Vergi Dairesi Müdürlüğü', N'HARRAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'HARRAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'63', N'Şanlıurfa', N'Harran', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7908-94bc-53c8daa69300', N'64260', N'Uşak Vergi Dairesi Müdürlüğü', N'UŞAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'USAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'64', N'Uşak', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7aa0-811d-b29ebd3c1149', N'64261', N'Banaz Vergi Dairesi Müdürlüğü', N'BANAZ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BANAZ VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'64', N'Uşak', N'Banaz', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-767d-9c81-f72e446c419e', N'64262', N'Eşme Vergi Dairesi Müdürlüğü', N'EŞME VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ESME VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'64', N'Uşak', N'Eşme', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7773-b1e7-19dc7fdd64d9', N'64263', N'Sivaslı Vergi Dairesi Müdürlüğü', N'SİVASLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SIVASLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'64', N'Uşak', N'Sivaslı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbb-7d19-925f-786f40cabe0e', N'64264', N'Ulubey Vergi Dairesi Müdürlüğü', N'ULUBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ULUBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'64', N'Uşak', N'Ulubey', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-7e23-aef0-61701bbe1e53', N'64265', N'Karahallı Vergi Dairesi Müdürlüğü', N'KARAHALLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARAHALLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'64', N'Uşak', N'Karahallı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-75f7-a310-548f1671af7a', N'65201', N'Erciş Vergi Dairesi Müdürlüğü', N'ERCİŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERCIS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'65', N'Van', N'Erciş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-7da5-a683-67b7ac56c83a', N'65202', N'Edremit Vergi Dairesi Müdürlüğü', N'EDREMİT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EDREMIT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'65', N'Van', N'Edremit', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-7077-87ef-80b0cc5c6882', N'65260', N'Van Vergi Dairesi Müdürlüğü', N'VAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'VAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'65', N'Van', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-7ae2-b4e0-b287da8681de', N'65261', N'Özalp Vergi Dairesi Müdürlüğü', N'ÖZALP VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'OZALP VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'65', N'Van', N'Özalp', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-706c-88f0-d5b59d33acdd', N'65262', N'Çaldıran Vergi Dairesi Müdürlüğü', N'ÇALDIRAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CALDIRAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'65', N'Van', N'Çaldıran', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-7e72-a2d6-26cbabd50dcd', N'65263', N'Muradiye Vergi Dairesi Müdürlüğü', N'MURADİYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'MURADIYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'65', N'Van', N'Muradiye', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-78d4-afd7-f8e908f09ad0', N'65264', N'Gevaş Vergi Dairesi Müdürlüğü', N'GEVAŞ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GEVAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'65', N'Van', N'Gevaş', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-7e9e-9213-35917e21de09', N'65265', N'Gürpınar Vergi Dairesi Müdürlüğü', N'GÜRPINAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GURPINAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'65', N'Van', N'Gürpınar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-7d98-a1ff-7253317c171c', N'65266', N'Başkale Vergi Dairesi Müdürlüğü', N'BAŞKALE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BASKALE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'65', N'Van', N'Başkale', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-7b36-8799-b6fd634c3d37', N'65267', N'Akdamar Vergi Dairesi Müdürlüğü', N'AKDAMAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKDAMAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'65', N'Van', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-737e-9997-217a6f747a1d', N'66260', N'Yozgat Vergi Dairesi Müdürlüğü', N'YOZGAT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YOZGAT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-7872-a727-757621cfa495', N'66261', N'Boğazlıyan Vergi Dairesi Müdürlüğü', N'BOĞAZLIYAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BOGAZLIYAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', N'Boğazlıyan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-7d54-981d-93f06bb65ff1', N'66262', N'Sorgun Vergi Dairesi Müdürlüğü', N'SORGUN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SORGUN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', N'Sorgun', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-717a-a1ab-f70b2e45f3ed', N'66263', N'Yerköy Vergi Dairesi Müdürlüğü', N'YERKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YERKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', N'Yerköy', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbc-793f-8985-412a943c79c4', N'66264', N'Akdağmadeni Vergi Dairesi Müdürlüğü', N'AKDAĞMADENİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKDAGMADENI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', N'Akdağmadeni', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbd-7f6d-95c1-e5410ffc8221', N'66265', N'Şefaatli Vergi Dairesi Müdürlüğü', N'ŞEFAATLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SEFAATLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', N'Şefaatli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbd-71f8-a6b4-3e6d7099d65b', N'66266', N'Sarıkaya Vergi Dairesi Müdürlüğü', N'SARIKAYA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARIKAYA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', N'Sarıkaya', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbd-79d1-a199-74eb74bad7ba', N'66267', N'Çekerek Vergi Dairesi Müdürlüğü', N'ÇEKEREK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CEKEREK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', N'Çekerek', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbd-7d2e-a1d8-b772b6712b39', N'66268', N'Çayıralan Vergi Dairesi Müdürlüğü', N'ÇAYIRALAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAYIRALAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', N'Çayıralan', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbd-7969-b2a8-7b9429ee1c8a', N'66269', N'Aydıncık Vergi Dairesi Müdürlüğü', N'AYDINCIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AYDINCIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', N'Aydıncık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbd-73aa-9342-d3744bcc3f56', N'66270', N'Saraykent Vergi Dairesi Müdürlüğü', N'SARAYKENT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARAYKENT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', N'Saraykent', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbd-78f3-84b0-ff4d6cb2184e', N'66271', N'Çamlık Vergi Dairesi Müdürlüğü', N'ÇAMLIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAMLIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'66', N'Yozgat', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbd-78e7-82f9-f5e3c248859f', N'67201', N'Uzunmehmet Vergi Dairesi Müdürlüğü', N'UZUNMEHMET VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'UZUNMEHMET VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'67', N'Zonguldak', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbe-793d-9e04-4ccc4b2f67a4', N'67261', N'Ereğli Vergi Dairesi Müdürlüğü', N'EREĞLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'EREGLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'67', N'Zonguldak', N'Ereğli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbf-713a-ae05-c6f3b2abe4e9', N'67263', N'Çaycuma Vergi Dairesi Müdürlüğü', N'ÇAYCUMA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CAYCUMA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'67', N'Zonguldak', N'Çaycuma', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bbf-75b5-b169-fa145491240a', N'67264', N'Devrek Vergi Dairesi Müdürlüğü', N'DEVREK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DEVREK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'67', N'Zonguldak', N'Devrek', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-75ec-a2ef-aa9665209f00', N'67265', N'Alaplı Vergi Dairesi Müdürlüğü', N'ALAPLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALAPLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'67', N'Zonguldak', N'Alaplı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-7a90-920e-6f6b0e41a1f8', N'67266', N'Gökçebey Vergi Dairesi Müdürlüğü', N'GÖKÇEBEY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOKCEBEY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'67', N'Zonguldak', N'Gökçebey', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-7cb1-90ba-a771a07307f3', N'67280', N'Kara Elmas Vergi Dairesi Müdürlüğü', N'KARA ELMAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARA ELMAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'67', N'Zonguldak', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-7e17-af87-4f2b3e617f9d', N'68201', N'Aksaray Vergi Dairesi Müdürlüğü', N'AKSARAY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKSARAY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'68', N'Aksaray', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-7deb-b4b6-2fe41832a733', N'68202', N'Ortaköy Vergi Dairesi Müdürlüğü', N'ORTAKÖY VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ORTAKOY VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'68', N'Aksaray', N'Ortaköy', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-779e-8a29-01a7e1352985', N'68203', N'Eskil Vergi Dairesi Müdürlüğü', N'ESKİL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ESKIL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'68', N'Aksaray', N'Eskil', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-73c8-8156-6780a71c81e5', N'68204', N'Gülağaç Vergi Dairesi Müdürlüğü', N'GÜLAĞAÇ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GULAGAC VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'68', N'Aksaray', N'Gülağaç', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-79cd-b1cf-e7db2e817aa3', N'68205', N'Ağaçören Vergi Dairesi Müdürlüğü', N'AĞAÇÖREN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AGACOREN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'68', N'Aksaray', N'Ağaçören', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-70b0-a3cf-09f94860711d', N'68206', N'Güzelyurt Vergi Dairesi Müdürlüğü', N'GÜZELYURT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GUZELYURT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'68', N'Aksaray', N'Güzelyurt', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-72b3-8a93-b072bbedbf55', N'68207', N'Sultanhanı Vergi Dairesi Müdürlüğü', N'SULTANHANI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SULTANHANI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'68', N'Aksaray', N'Sultanhanı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-745d-9832-9ab0ae0cb394', N'69201', N'Bayburt Vergi Dairesi Müdürlüğü', N'BAYBURT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BAYBURT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'69', N'Bayburt', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc0-79a8-8fe7-76320af12feb', N'70201', N'Karaman Vergi Dairesi Müdürlüğü', N'KARAMAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARAMAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'70', N'Karaman', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-77fe-84f4-3b74499b510e', N'70202', N'Ermenek Vergi Dairesi Müdürlüğü', N'ERMENEK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ERMENEK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'70', N'Karaman', N'Ermenek', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-7346-ba80-b08b54b5b195', N'70203', N'Sarıveliler Vergi Dairesi Müdürlüğü', N'SARIVELİLER VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SARIVELILER VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'70', N'Karaman', N'Sarıveliler', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-7f5a-86c7-b4c246b8f797', N'70204', N'Larende Vergi Dairesi Müdürlüğü', N'LARENDE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'LARENDE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'70', N'Karaman', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-77c2-949f-665ac078bc79', N'71201', N'Irmak Vergi Dairesi Müdürlüğü', N'IRMAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IRMAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'71', N'Kırıkkale', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-7658-80c2-403e0436fe01', N'71202', N'Kaletepe Vergi Dairesi Müdürlüğü', N'KALETEPE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KALETEPE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'71', N'Kırıkkale', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-7d56-81f8-a48b768f8ab5', N'71203', N'Keskin Vergi Dairesi Müdürlüğü', N'KESKİN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KESKIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'71', N'Kırıkkale', N'Keskin', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-7de0-b672-7cec018e277e', N'71204', N'Delice Vergi Dairesi Müdürlüğü', N'DELİCE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DELICE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'71', N'Kırıkkale', N'Delice', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-7fb1-b0ef-fdad1d695aaa', N'71205', N'Kırıkkale Vergi Dairesi Müdürlüğü', N'KIRIKKALE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KIRIKKALE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'71', N'Kırıkkale', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-734e-aee3-e7133fd771e6', N'72260', N'Batman Vergi Dairesi Müdürlüğü', N'BATMAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BATMAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'72', N'Batman', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-75ad-b992-97f1d7c54950', N'72261', N'Kozluk Vergi Dairesi Müdürlüğü', N'KOZLUK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KOZLUK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'72', N'Batman', N'Kozluk', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-72bb-8c20-0c345c8d1e8f', N'72262', N'Raman Vergi Dairesi Müdürlüğü', N'RAMAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'RAMAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'72', N'Batman', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-7b1e-8086-fe9c5465e8f7', N'73260', N'Şırnak Vergi Dairesi Müdürlüğü', N'ŞIRNAK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SIRNAK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'73', N'Şırnak', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-7cd2-8702-704159243321', N'73261', N'Cizre Vergi Dairesi Müdürlüğü', N'CİZRE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CIZRE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'73', N'Şırnak', N'Cizre', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-7f06-92e8-e0551b618748', N'73262', N'Silopi Vergi Dairesi Müdürlüğü', N'SİLOPİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SILOPI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'73', N'Şırnak', N'Silopi', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-76a3-bea5-be185fb8e6c3', N'73263', N'Uludere Vergi Dairesi Müdürlüğü', N'ULUDERE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ULUDERE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'73', N'Şırnak', N'Uludere', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-761f-9cf4-060d8de46207', N'73264', N'İdil Vergi Dairesi Müdürlüğü', N'İDİL VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IDIL VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'73', N'Şırnak', N'İdil', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc1-7adb-93bc-40b8bef1ce2c', N'74260', N'Bartın Vergi Dairesi Müdürlüğü', N'BARTIN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BARTIN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'74', N'Bartın', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-7a8e-bb79-33e74bf011e6', N'74261', N'Ulus Vergi Dairesi Müdürlüğü', N'ULUS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ULUS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'74', N'Bartın', N'Ulus', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-7cd1-b8fa-7314bd66fcc7', N'74262', N'Amasra Vergi Dairesi Müdürlüğü', N'AMASRA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AMASRA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'74', N'Bartın', N'Amasra', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-77c5-b9f6-c07d06fa5d66', N'75201', N'Ardahan Vergi Dairesi Müdürlüğü', N'ARDAHAN VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARDAHAN VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'75', N'Ardahan', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-7865-848b-c2bc45a99857', N'75202', N'Göle Vergi Dairesi Müdürlüğü', N'GÖLE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOLE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'75', N'Ardahan', N'Göle', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-794a-8024-eb75fba8d96f', N'76201', N'Iğdır Vergi Dairesi Müdürlüğü', N'IĞDIR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'IGDIR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'76', N'Iğdır', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-7d09-b556-1f2376d1e2b0', N'76202', N'Tuzluca Vergi Dairesi Müdürlüğü', N'TUZLUCA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TUZLUCA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'76', N'Iğdır', N'Tuzluca', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-7dc9-8bce-2f78d8fc576e', N'76203', N'Aras Vergi Dairesi Müdürlüğü', N'ARAS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARAS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'76', N'Iğdır', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-7097-b1d7-16a6bf6c6741', N'77201', N'Yalova Vergi Dairesi Müdürlüğü', N'YALOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YALOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'77', N'Yalova', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-741e-8f3d-acf078553d2c', N'77202', N'Çınarcık Vergi Dairesi Müdürlüğü', N'ÇINARCIK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CINARCIK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'77', N'Yalova', N'Çınarcık', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-7dbf-96e0-8f708552d8e2', N'77203', N'Altınova Vergi Dairesi Müdürlüğü', N'ALTINOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ALTINOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'77', N'Yalova', N'Altınova', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-7f12-a99b-9d4c3f2736fc', N'77204', N'Armutlu Vergi Dairesi Müdürlüğü', N'ARMUTLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ARMUTLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'77', N'Yalova', N'Armutlu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-766e-8b5b-ec6776701e67', N'78201', N'Karabük Vergi Dairesi Müdürlüğü', N'KARABÜK VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KARABUK VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'78', N'Karabük', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-7cfc-a0a9-b5a375475dec', N'78202', N'Yenice Vergi Dairesi Müdürlüğü', N'YENİCE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YENICE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'78', N'Karabük', N'Yenice', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-74dd-a587-6934f5b4464d', N'78203', N'Eskipazar Vergi Dairesi Müdürlüğü', N'ESKİPAZAR VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'ESKIPAZAR VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'78', N'Karabük', N'Eskipazar', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc2-7107-a353-88ea9dda9945', N'78260', N'Safranbolu Vergi Dairesi Müdürlüğü', N'SAFRANBOLU VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'SAFRANBOLU VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'78', N'Karabük', N'Safranbolu', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7d5d-9728-4de2f6afdedd', N'78261', N'Demirkent Vergi Dairesi Müdürlüğü', N'DEMİRKENT VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DEMIRKENT VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'78', N'Karabük', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-72fa-9891-b5752b02c6c0', N'79201', N'Kilis Vergi Dairesi Müdürlüğü', N'KİLİS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KILIS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'79', N'Kilis', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-70d2-9d37-81924f54b8a0', N'80201', N'Osmaniye Vergi Dairesi Müdürlüğü', N'OSMANİYE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'OSMANIYE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'80', N'Osmaniye', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7fa1-8e20-b7ab57128ae5', N'80202', N'Düziçi Vergi Dairesi Müdürlüğü', N'DÜZİÇİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DUZICI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'80', N'Osmaniye', N'Düziçi', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7d31-b8e0-e539512e65bc', N'80203', N'Bahçe Vergi Dairesi Müdürlüğü', N'BAHÇE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'BAHCE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'80', N'Osmaniye', N'Bahçe', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-70fe-8e01-d72b9fee50a6', N'80204', N'Toprakkale Vergi Dairesi Müdürlüğü', N'TOPRAKKALE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'TOPRAKKALE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'80', N'Osmaniye', N'Toprakkale', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7cea-a224-7217fdea3cfc', N'80205', N'Amanos Vergi Dairesi Müdürlüğü', N'AMANOS VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AMANOS VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'80', N'Osmaniye', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7606-9446-939aa376ee7c', N'80260', N'Kadirli Vergi Dairesi Müdürlüğü', N'KADİRLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KADIRLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'80', N'Osmaniye', N'Kadirli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7fdc-9a36-491a43d06281', N'81260', N'Düzce Vergi Dairesi Müdürlüğü', N'DÜZCE VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'DUZCE VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'81', N'Düzce', NULL, NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7c57-954f-7cfd1e121eec', N'81261', N'Akçakoca Vergi Dairesi Müdürlüğü', N'AKÇAKOCA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'AKCAKOCA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'81', N'Düzce', N'Akçakoca', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7c1e-a192-9d808d7bc445', N'81262', N'Gölyaka Vergi Dairesi Müdürlüğü', N'GÖLYAKA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GOLYAKA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'81', N'Düzce', N'Gölyaka', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7692-aafb-24de5a9efdbc', N'81263', N'Kaynaşlı Vergi Dairesi Müdürlüğü', N'KAYNAŞLI VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'KAYNASLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'81', N'Düzce', N'Kaynaşlı', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7da9-852a-cf22ed90831f', N'81264', N'Gümüşova Vergi Dairesi Müdürlüğü', N'GÜMÜŞOVA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'GUMUSOVA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'81', N'Düzce', N'Gümüşova', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7e35-865e-55730849ad04', N'81265', N'Cumayeri Vergi Dairesi Müdürlüğü', N'CUMAYERİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CUMAYERI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'81', N'Düzce', N'Cumayeri', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7509-8f3f-8ddd455537a6', N'81266', N'Çilimli Vergi Dairesi Müdürlüğü', N'ÇİLİMLİ VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'CILIMLI VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'81', N'Düzce', N'Çilimli', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13'),
        ('01a118c9-2bc3-7599-beb7-ff2e896bb457', N'81267', N'Yığılca Vergi Dairesi Müdürlüğü', N'YIĞILCA VERGİ DAİRESİ MÜDÜRLÜĞÜ', N'YIGILCA VERGI DAIRESI MUDURLUGU', N'VergiDairesiMudurlugu', N'81', N'Düzce', N'Yığılca', NULL, 0, '2026-10-08', NULL, '01a118c9-29aa-7ef2-9f05-783f5dc8df13');
END
GO

SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 15000;
GO

IF ISNULL(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'ALTER ANY SECURITY POLICY'), 0) <> 1
    THROW 51050, N'GIB sema 5 icin ALTER ANY SECURITY POLICY yetkili veritabani yoneticisi gerekir. Degisiklik uygulanmadi.', 1;

IF OBJECT_ID(N'dbo.SchemaInfo', N'U') IS NULL
    THROW 51051, N'Mevcut veritabani semasi bulunamadi. Tam kurulum dosyasini kullanin.', 1;

BEGIN TRANSACTION;

DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = N'Exclusive',
    @LockOwner = N'Transaction', @LockTimeout = 15000;
IF @lockResult < 0
    THROW 51052, N'Sema yukseltme kilidi alinamadi. Degisiklik uygulanmadi.', 1;

IF COL_LENGTH(N'dbo.Users', N'RowVersion') IS NULL
    ALTER TABLE dbo.Users ADD RowVersion rowversion NOT NULL;

IF COL_LENGTH(N'dbo.OutboxEvents', N'LeaseId') IS NULL
    ALTER TABLE dbo.OutboxEvents ADD LeaseId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.OutboxEvents', N'LeaseUntil') IS NULL
    ALTER TABLE dbo.OutboxEvents ADD LeaseUntil datetimeoffset(7) NULL;
IF COL_LENGTH(N'dbo.OutboxEvents', N'NextAttemptAt') IS NULL
    ALTER TABLE dbo.OutboxEvents ADD NextAttemptAt datetimeoffset(7) NULL;

IF COL_LENGTH(N'dbo.Messages', N'LeaseId') IS NULL
    ALTER TABLE dbo.Messages ADD LeaseId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.Messages', N'OutboxEventId') IS NULL
    ALTER TABLE dbo.Messages ADD OutboxEventId bigint NULL;

IF COL_LENGTH(N'dbo.IntegrationDeliveries', N'LeaseId') IS NULL
    ALTER TABLE dbo.IntegrationDeliveries ADD LeaseId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.IntegrationDeliveries', N'OutboxEventId') IS NULL
    ALTER TABLE dbo.IntegrationDeliveries ADD OutboxEventId bigint NULL;

IF COL_LENGTH(N'dbo.Integrations', N'SyncCheckpointAt') IS NULL
    ALTER TABLE dbo.Integrations ADD SyncCheckpointAt datetimeoffset(7) NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Messages') AND name = N'UX_Messages_Outbox')
    EXEC(N'CREATE UNIQUE INDEX UX_Messages_Outbox ON dbo.Messages (OutboxEventId, Channel, Recipient, TemplateKey) WHERE OutboxEventId IS NOT NULL');
ELSE IF NOT EXISTS (SELECT 1 FROM sys.indexes i JOIN sys.index_columns c ON c.object_id = i.object_id AND c.index_id = i.index_id
    WHERE i.object_id = OBJECT_ID(N'dbo.Messages') AND i.name = N'UX_Messages_Outbox' AND COL_NAME(c.object_id, c.column_id) = N'TemplateKey')
    EXEC(N'CREATE UNIQUE INDEX UX_Messages_Outbox ON dbo.Messages (OutboxEventId, Channel, Recipient, TemplateKey) WHERE OutboxEventId IS NOT NULL WITH (DROP_EXISTING = ON)');

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.IntegrationDeliveries') AND name = N'UX_IntegrationDeliveries_Outbox')
    EXEC(N'CREATE UNIQUE INDEX UX_IntegrationDeliveries_Outbox ON dbo.IntegrationDeliveries (OutboxEventId, IntegrationId, EventType, ExternalId) WHERE OutboxEventId IS NOT NULL');

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes i
    JOIN sys.index_columns c ON c.object_id = i.object_id AND c.index_id = i.index_id
    WHERE i.object_id = OBJECT_ID(N'dbo.OutboxEvents') AND i.name = N'IX_OutboxEvents_Pending'
      AND c.column_id = COLUMNPROPERTY(i.object_id, N'LeaseUntil', 'ColumnId') AND c.is_included_column = 1)
BEGIN
    DECLARE @replaceIndex nvarchar(30) = CASE WHEN EXISTS (
        SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.OutboxEvents') AND name = N'IX_OutboxEvents_Pending')
        THEN N' WITH (DROP_EXISTING = ON)' ELSE N'' END;
    DECLARE @outboxIndex nvarchar(max) = N'CREATE INDEX IX_OutboxEvents_Pending ON dbo.OutboxEvents (Id)
        INCLUDE (TenantId, ProcessedAt, LeaseUntil, NextAttemptAt) WHERE ProcessedAt IS NULL' + @replaceIndex;
    EXEC sys.sp_executesql @outboxIndex;
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.IntegrationDeliveries') AND name = N'IX_IntegrationDeliveries_OutboundDue')
    EXEC(N'CREATE INDEX IX_IntegrationDeliveries_OutboundDue ON dbo.IntegrationDeliveries (NextAttemptAt, Id)
        INCLUDE (TenantId, LeaseId) WHERE Direction = ''Out'' AND Status = ''Pending'';');

IF OBJECT_ID(N'dbo.fn_TenantAccess', N'IF') IS NULL
    EXEC(N'CREATE FUNCTION dbo.fn_TenantAccess (@TenantId uniqueidentifier)
        RETURNS TABLE WITH SCHEMABINDING AS RETURN
        SELECT 1 AS Allowed
        WHERE @TenantId = CAST(SESSION_CONTEXT(N''TenantId'') AS uniqueidentifier)
            OR CAST(SESSION_CONTEXT(N''SystemContext'') AS bit) = 1;');

DECLARE @policyId int = (SELECT object_id FROM sys.security_policies
    WHERE name = N'TenantIsolation' AND schema_id = SCHEMA_ID(N'dbo'));
DECLARE @filter tinyint = 0, @afterInsert tinyint = 1, @afterUpdate tinyint = 2;
DECLARE @expected TABLE (TableName sysname NOT NULL, TargetId int NULL, Operation tinyint NOT NULL);

INSERT INTO @expected (TableName, TargetId, Operation)
    SELECT t.name, OBJECT_ID(N'dbo.' + QUOTENAME(t.name), N'U'), p.operation
    FROM (VALUES
        (N'Invoices', 1), (N'InvoiceStatusHistory', 0), (N'InvoiceActions', 0), (N'AuditEvents', 0),
        (N'IncomingInvoices', 1), (N'DocumentSequences', 0), (N'Customers', 1), (N'Products', 1),
        (N'TenantSettings', 1), (N'Users', 1), (N'ApiKeys', 1), (N'TenantLogos', 1), (N'OutboxEvents', 1),
        (N'Messages', 1), (N'Integrations', 1), (N'IntegrationOrders', 1), (N'IntegrationDeliveries', 1)
    ) AS t(name, block_updates)
    CROSS JOIN (VALUES (@filter), (@afterInsert), (@afterUpdate)) AS p(operation)
    WHERE p.operation <> @afterUpdate OR t.block_updates = 1;

IF EXISTS (SELECT 1 FROM @expected WHERE TargetId IS NULL)
    THROW 51054, N'Firma satir guvenligi icin gereken bir tablo bulunamadi. Degisiklik uygulanmadi.', 1;

IF EXISTS (
    SELECT 1 FROM @expected e
    JOIN sys.security_predicates p ON p.object_id = @policyId AND p.target_object_id = e.TargetId
        AND ((e.Operation = @filter AND p.predicate_type = 0) OR (p.predicate_type = 1 AND p.operation = e.Operation))
    WHERE p.predicate_definition <> N'([dbo].[fn_TenantAccess]([TenantId]))')
    THROW 51053, N'Mevcut firma satir guvenligi tanimi beklenen tanimla uyusmuyor. Degisiklik uygulanmadi.', 1;

DECLARE @predicates nvarchar(max);
SELECT @predicates = STRING_AGG(
    CONVERT(nvarchar(max), N'ADD ' + CASE WHEN e.Operation = @filter THEN N'FILTER' ELSE N'BLOCK' END
        + N' PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.' + QUOTENAME(e.TableName)
        + CASE e.Operation WHEN @afterInsert THEN N' AFTER INSERT' WHEN @afterUpdate THEN N' AFTER UPDATE' ELSE N'' END), N', ')
    WITHIN GROUP (ORDER BY e.TableName, e.Operation)
FROM @expected e
WHERE NOT EXISTS (
    SELECT 1 FROM sys.security_predicates p
    WHERE p.object_id = @policyId AND p.target_object_id = e.TargetId
      AND ((e.Operation = @filter AND p.predicate_type = 0) OR (p.predicate_type = 1 AND p.operation = e.Operation)));

IF @predicates IS NOT NULL
BEGIN
    DECLARE @policyDdl nvarchar(max) = CASE WHEN @policyId IS NULL
        THEN N'CREATE SECURITY POLICY dbo.TenantIsolation ' + @predicates + N' WITH (STATE = ON, SCHEMABINDING = ON);'
        ELSE N'ALTER SECURITY POLICY dbo.TenantIsolation ' + @predicates + N';' END;
    EXEC sys.sp_executesql @policyDdl;
END;

IF EXISTS (SELECT 1 FROM sys.security_policies WHERE object_id = @policyId AND is_enabled = 0)
    EXEC(N'ALTER SECURITY POLICY dbo.TenantIsolation WITH (STATE = ON);');

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WITH (UPDLOCK, HOLDLOCK) WHERE Version = 5)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (5, N'Olay ve teslimat kiraları, kullanıcı eşzamanlılığı, firma satır güvenliği ve sipariş ilerlemesi');

COMMIT TRANSACTION;
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.SchemaInfo', N'U') IS NULL OR OBJECT_ID(N'dbo.AuditEvents', N'U') IS NULL
    THROW 51160, N'Önce GIB Framework şema 5 kurulumunu tamamlayın.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 5)
    THROW 51161, N'Önce 06-Upgrade-Schema.sql betiğini çalıştırın.', 1;

IF (SELECT compatibility_level FROM sys.databases WHERE database_id = DB_ID()) < 130
    THROW 51162, N'Denetim rol filtresi için SQL veritabanı uyumluluk seviyesi en az 130 olmalıdır.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.security_policies WHERE object_id = OBJECT_ID(N'dbo.TenantIsolation', N'SP') AND is_enabled = 1)
    THROW 51164, N'Etkin TenantIsolation politikası bulunamadı. Yetkili bir hesapla önce 06-Upgrade-Schema.sql betiğini yeniden çalıştırın.', 1;

BEGIN TRANSACTION;

DECLARE @result int;
EXEC @result = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @result < 0 THROW 51163, N'Şema yükseltme kilidi alınamadı.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.AuditEvents') AND name = N'IX_AuditEvents_Tenant_User_Sequence')
    CREATE INDEX IX_AuditEvents_Tenant_User_Sequence ON dbo.AuditEvents (TenantId, UserId, Sequence DESC);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.AuditEvents') AND name = N'IX_AuditEvents_Tenant_Action_Sequence')
    CREATE INDEX IX_AuditEvents_Tenant_Action_Sequence ON dbo.AuditEvents (TenantId, Action, Sequence DESC);

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 6)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (6, N'Denetim izinde kullanıcı ve işlem sorgusu indeksleri');

COMMIT TRANSACTION;
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.SchemaInfo', N'U') IS NULL
    THROW 51170, N'Önce GIB Framework şema 6 kurulumunu tamamlayın.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 6)
    THROW 51170, N'Önce 07-Upgrade-Schema.sql betiğini çalıştırın.', 1;

BEGIN TRANSACTION;

DECLARE @result int;
EXEC @result = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @result < 0 THROW 51171, N'Şema yükseltme kilidi alınamadı.', 1;

IF OBJECT_ID(N'dbo.PasswordResetIntake', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PasswordResetIntake (
        Id          uniqueidentifier NOT NULL CONSTRAINT PK_PasswordResetIntake PRIMARY KEY,
        UserCode    nvarchar(50)     NOT NULL,
        Ip          nvarchar(45)     NULL,
        RequestedAt datetimeoffset   NOT NULL
    );
END;

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 7)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (7, N'Parola sıfırlama talep kuyruğu');

COMMIT TRANSACTION;
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.SchemaInfo', N'U') IS NULL
    THROW 51180, N'Önce GIB Framework temel veritabanı şemasını kurun.', 1;
GO

BEGIN TRANSACTION;

DECLARE @result int;
EXEC @result = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @result < 0 THROW 51181, N'Şema yükseltme kilidi alınamadı.', 1;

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
END
ELSE
BEGIN
    IF COL_LENGTH(N'dbo.Orders', N'CostTotal') IS NULL ALTER TABLE dbo.Orders ADD CostTotal decimal(18, 2) NOT NULL CONSTRAINT DF_Orders_Cost2 DEFAULT (0);
    IF COL_LENGTH(N'dbo.Orders', N'CommissionTotal') IS NULL ALTER TABLE dbo.Orders ADD CommissionTotal decimal(18, 2) NOT NULL CONSTRAINT DF_Orders_Comm2 DEFAULT (0);
    IF COL_LENGTH(N'dbo.Orders', N'RefundAmount') IS NULL ALTER TABLE dbo.Orders ADD RefundAmount decimal(18, 2) NOT NULL CONSTRAINT DF_Orders_Ref2 DEFAULT (0);
    IF COL_LENGTH(N'dbo.Orders', N'HistoryJson') IS NULL ALTER TABLE dbo.Orders ADD HistoryJson nvarchar(max) NULL;
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Orders') AND name = N'IX_Orders_Tenant_OrderedAt')
        EXEC(N'CREATE INDEX IX_Orders_Tenant_OrderedAt ON dbo.Orders (TenantId, OrderedAt DESC);');
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Orders') AND name = N'UX_Orders_Tenant_Number')
        EXEC(N'CREATE UNIQUE INDEX UX_Orders_Tenant_Number ON dbo.Orders (TenantId, OrderNumber);');
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Orders') AND name = N'UX_Orders_Tenant_ExternalId')
        EXEC(N'CREATE UNIQUE INDEX UX_Orders_Tenant_ExternalId ON dbo.Orders (TenantId, ExternalId) WHERE ExternalId IS NOT NULL;');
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

MERGE dbo.CargoCarrierDefinitions AS t
USING (VALUES
    ('Kargonomi',    N'Kargonomi',                 N'Kargonomi Kargo Aracılık Hizmetleri A.Ş.',          NULL,                                  NULL,         N'https://www.kargonomi.com.tr',    N'https://app.kargonomi.com.tr/api/v1',                                              N'https://www.kargonomi.com.tr/kargo-takip?code={code}',                                  N'kargonomi',         NULL, 1, 1, 1, 'BearerToken',              N'["ApiKey (Bearer Token)","AccountCode (Warehouse ID - Opsiyonel)","ApiSecret (Webhook Secret - Opsiyonel)"]', 1, 1, 1, 1, 1, 1, 1, N'https://www.kargonomi.com.tr/help/api-dokumantasyonu/kargonomi-api/',                'CONTRACT_VERIFIED', 10),
    ('Navlungo',     N'Navlungo',                  N'Navlungo Lojistik ve Teknoloji A.Ş.',               N'Pendik Vergi Dairesi',               '6300954627', N'https://www.navlungo.com',        N'https://domestic-api.navlungo.com/v2.1',                                           N'https://www.navlungo.com/tracking?code={code}',                                         N'navlungo',          NULL, 1, 0, 1, 'OAuth2ClientCredentials',  N'["ApiKey (Client ID)","ApiSecret (Client Secret)","AccountCode (Store/Customer ID)"]',                       1, 0, 1, 1, 1, 1, 0, N'https://domestic-docs.navlungo.com/v2-1',                                            'CONTRACT_VERIFIED', 20),
    ('ArasKargo',    N'Aras Kargo',                N'Aras Kargo Yurt İçi Yurt Dışı Taşımacılık A.Ş.',    N'Büyük Mükellefler Vergi Dairesi',    '0720039666', N'https://www.araskargo.com.tr',    N'https://customerapi.araskargo.com.tr',                                             N'https://kargotakip.araskargo.com.tr/mainpage.aspx?code={code}',                         N'aras,araskargo',       1, 0, 0, 1, 'SoapCredentials',          N'["ApiKey (Kullanıcı Adı)","ApiSecret (Şifre)","AccountCode (Müşteri/Sözleşme Kodu)"]',                       0, 0, 1, 0, 1, 1, 0, N'https://customerapi.araskargo.com.tr',                                               'IMPLEMENTED_LIVE_VERIFICATION_REQUIRED', 30),
    ('DhlEcommerce', N'DHL eCommerce / MNG Kargo', N'MNG Kargo Yurtiçi ve Yurtdışı Taşımacılık A.Ş.',    N'Büyük Mükellefler Vergi Dairesi',    '6080712084', N'https://www.dhlecommerce.com.tr', N'https://api.mngkargo.com.tr/mngapi/api',                                           N'https://kargotakip.dhlecommerce.com.tr/?gonderino={code}',                              N'mng,dhl,dhlecommerce', 3, 0, 0, 1, 'IbmClientAndJwt',          N'["AccountCode (Müşteri No)","ApiKey (X-IBM-Client-Id)","ApiSecret (Şifre / X-IBM-Client-Secret)"]',          0, 0, 1, 1, 1, 1, 0, N'https://apizone.mngkargo.com.tr/en/api',                                             'CONTRACT_VERIFIED', 40),
    ('YurticiKargo', N'Yurtiçi Kargo',             N'Yurtiçi Kargo Servisi A.Ş.',                        N'Büyük Mükellefler Vergi Dairesi',    '9860008925', N'https://www.yurticikargo.com',    N'https://ws.yurticikargo.com:8443/KOPSWebServices/ShippingOrderDispatcherServices', N'https://www.yurticikargo.com/tr/online-servisler/gonderi-sorgula?code={code}',          N'yurtici,yurticikargo', 2, 0, 0, 1, 'KopsSoapCredentials',      N'["ApiKey (WS Kullanıcı Adı)","ApiSecret (WS Şifre)","AccountCode (Müşteri Kodu)"]',                          0, 0, 1, 0, 1, 1, 0, N'https://ws.yurticikargo.com:8443/KOPSWebServices/ShippingOrderDispatcherServices',   'CONTRACT_VERIFIED', 50),
    ('UpsKargo',     N'UPS Kargo',                 N'UPS Hızlı Kargo Taşımacılığı A.Ş.',                 N'Büyük Mükellefler Vergi Dairesi',    '9170014856', N'https://www.ups.com/tr',          N'https://onlinetools.ups.com/api',                                                  N'https://www.ups.com/track?loc=tr_TR&tracknum={code}',                                   N'ups,upskargo',         7, 0, 0, 1, 'OAuth2ClientCredentials',  N'["ApiKey (Client ID)","ApiSecret (Client Secret)","AccountCode (Shipper/Account No)"]',                      1, 0, 1, 1, 1, 1, 0, N'https://developer.ups.com/',                                                         'CONTRACT_VERIFIED', 60),
    ('KolayGelsin',  N'Kolay Gelsin',              N'Kolay Gelsin Dağıtım Hizmetleri A.Ş.',              N'Alemdağ Vergi Dairesi',              '2910804196', N'https://www.kolaygelsin.com',     N'https://api.kolaygelsin.com',                                                      N'https://esube.kolaygelsin.com/shipments?trackingNumber={code}',                         N'kolaygelsin',          8, 0, 0, 1, 'BearerToken',              N'["ApiKey (API Token)","AccountCode (Müşteri Kodu)"]',                                                        0, 0, 1, 1, 1, 1, 0, N'https://api.kolaygelsin.com',                                                        'IMPLEMENTED_LIVE_VERIFICATION_REQUIRED', 70),
    ('PttKargo',     N'PTT Kargo (PttAVM)',        N'Posta ve Telgraf Teşkilatı Anonim Şirketi (PTT A.Ş.)', N'Ankara Kurumlar Vergi Dairesi',   '7320068060', N'https://www.ptt.gov.tr',          N'https://shipment.pttavm.com/api/v1',                                               N'https://gonderitakip.ptt.gov.tr/Track/Verify?q={code}',                                 N'ptt,pttkargo',         5, 0, 0, 1, 'ApiKeyAndAccessToken',     N'["ApiKey (Api-Key)","ApiSecret (Access-Token)","AccountCode (Warehouse ID)"]',                               0, 0, 1, 1, 1, 1, 0, N'https://developers.pttavm.com/tr/kargo-entegrasyonu',                                'CONTRACT_VERIFIED', 80),
    ('SuratKargo',   N'Sürat Kargo',               N'Port Kargo ve Lojistik A.Ş.',                       N'Üsküdar Vergi Dairesi',              '7321640262', N'https://www.suratkargo.com.tr',   N'https://api02.suratkargo.com.tr',                                                  N'https://www.suratkargo.com.tr/KargoTakip/?kargotakipno={code}',                         N'surat,suratkargo',     4, 0, 0, 1, 'UsernamePassword',         N'["AccountCode (Cari Kodu)","ApiKey (Web Servis Kullanıcı Adı)","ApiSecret (Şifre)"]',                        0, 0, 1, 1, 1, 1, 0, N'https://api02.suratkargo.com.tr/swagger/v2/swagger.json',                            'CONTRACT_VERIFIED', 90),
    ('HepsiJet',     N'hepsiJET',                  N'D Fast Dağıtım Hizmetleri ve Lojistik A.Ş.',        N'Kağıthane Vergi Dairesi',            '2650701090', N'https://www.hepsijet.com',        N'https://integration.hepsijet.com',                                                 N'https://www.hepsijet.com/gonderi-takibi/{code}',                                        N'hepsijet',             6, 0, 0, 1, 'BasicAndAuthToken',        N'["ApiKey (Kullanıcı Adı)","ApiSecret (Şifre)","AccountCode (Firma Kodu)"]',                                  0, 0, 1, 1, 1, 1, 0, N'https://developers.hepsiburada.com/tr/companies/hepsijet',                           'CONTRACT_VERIFIED', 100),
    ('AkmanKargo',         N'Akman Kargo',         N'Akman Kargo',         NULL, NULL, NULL, NULL, NULL, N'akman',      NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 900),
    ('AsilKargo',          N'Asil Kargo',          N'Asil Kargo',          NULL, NULL, NULL, NULL, NULL, N'asil',       NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 901),
    ('CargoX',             N'CargoX',              N'CargoX',              NULL, NULL, NULL, NULL, NULL, N'cargox',     NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 902),
    ('InterlineLogistics', N'Interline Logistics', N'Interline Logistics', NULL, NULL, NULL, NULL, NULL, N'interline',  NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 903),
    ('JessanKargo',        N'Jessan Kargo',        N'Jessan Kargo',        NULL, NULL, NULL, NULL, NULL, N'jessan',     NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 904),
    ('Kargoist',           N'Kargoist',            N'Kargoist',            NULL, NULL, NULL, NULL, NULL, N'kargoist',   NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 905),
    ('KargoTurk',          N'KargoTürk',           N'KargoTürk',           NULL, NULL, NULL, NULL, NULL, N'kargoturk',  NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 906),
    ('KozmoKargo',         N'Kozmo Kargo',         N'Kozmo Kargo',         NULL, NULL, NULL, NULL, NULL, N'kozmo',      NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 907),
    ('OfisKurye',          N'Ofis Kurye',          N'Ofis Kurye',          NULL, NULL, NULL, NULL, NULL, N'ofis',       NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 908),
    ('PointGrup',          N'Point Grup',          N'Point Grup',          NULL, NULL, NULL, NULL, NULL, N'point',      NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 909),
    ('Postrans',           N'Postrans',            N'Postrans',            NULL, NULL, NULL, NULL, NULL, N'postrans',   NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 910),
    ('TrendKargo',         N'Trend Kargo',         N'Trend Kargo',         NULL, NULL, NULL, NULL, NULL, N'trendkargo', NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 911),
    ('VerarKargo',         N'Verar Kargo',         N'Verar Kargo',         NULL, NULL, NULL, NULL, NULL, N'verar',      NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 912),
    ('Kargola',            N'Kargola',             N'Kargola',             NULL, NULL, NULL, NULL, NULL, N'kargola',    NULL, 0, 0, 0, 'None', N'[]', 0, 0, 0, 0, 0, 0, 0, NULL, 'EXCLUDED', 913)
) AS s (Code, BrandName, LegalTitle, TaxOffice, TaxId, Website, ApiBaseUrl, TrackingUrlTemplate, SlugTokens, KargonomiProviderId, IsAggregator, IsDefault, IsActive, AuthType, RequiredFieldsJson, SupportsLiveRates, SupportsDrafts, SupportsShipmentCreation, SupportsOfficialPdfLabel, SupportsTracking, SupportsCancellation, SupportsWebhooks, OfficialDocsUrl, IntegrationStatus, SortOrder)
ON t.Code = s.Code
WHEN NOT MATCHED THEN
    INSERT (Code, BrandName, LegalTitle, TaxOffice, TaxId, Website, ApiBaseUrl, TrackingUrlTemplate, SlugTokens, KargonomiProviderId, IsAggregator, IsDefault, IsActive, AuthType, RequiredFieldsJson, SupportsLiveRates, SupportsDrafts, SupportsShipmentCreation, SupportsOfficialPdfLabel, SupportsTracking, SupportsCancellation, SupportsWebhooks, OfficialDocsUrl, IntegrationStatus, SortOrder)
    VALUES (s.Code, s.BrandName, s.LegalTitle, s.TaxOffice, s.TaxId, s.Website, s.ApiBaseUrl, s.TrackingUrlTemplate, s.SlugTokens, s.KargonomiProviderId, s.IsAggregator, s.IsDefault, s.IsActive, s.AuthType, s.RequiredFieldsJson, s.SupportsLiveRates, s.SupportsDrafts, s.SupportsShipmentCreation, s.SupportsOfficialPdfLabel, s.SupportsTracking, s.SupportsCancellation, s.SupportsWebhooks, s.OfficialDocsUrl, s.IntegrationStatus, s.SortOrder);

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
        ReceiverCity        nvarchar(100)     NOT NULL,
        ReceiverDistrict    nvarchar(100)     NULL,
        ReceiverAddress     nvarchar(500)     NOT NULL,
        WeightKg            decimal(10, 2)    NOT NULL CONSTRAINT DF_CargoShipments_Wt DEFAULT (1),
        Desi                decimal(10, 2)    NOT NULL CONSTRAINT DF_CargoShipments_Desi DEFAULT (1),
        PackageCount        int               NOT NULL CONSTRAINT DF_CargoShipments_Pkg DEFAULT (1),
        QuotedPrice         decimal(18, 2)    NOT NULL CONSTRAINT DF_CargoShipments_Price DEFAULT (0),
        ConfirmedPrice      decimal(18, 2)    NULL,
        ActualCost          decimal(18, 2)    NULL,
        CancellationReason  nvarchar(400)     NULL,
        ProviderError       nvarchar(1000)    NULL,
        ReceiverEmail       nvarchar(200)     NULL,
        NotificationSentAt  datetimeoffset(7) NULL,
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

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 8)
    INSERT dbo.SchemaInfo (Version, Description)
    VALUES (8, N'Kargo, Siparişler, Raporlar, Cari/Stok Ekleri, Yedekleme ve Gelişmiş Güvenlik tabloları');

DECLARE @extPolicyId int = OBJECT_ID(N'dbo.TenantIsolation', N'SP');
IF @extPolicyId IS NOT NULL
BEGIN
    DECLARE @extFilter tinyint = 255, @extAfterInsert tinyint = 1, @extAfterUpdate tinyint = 2;
    DECLARE @extExpected TABLE (TableName sysname NOT NULL, TargetId int NULL, Operation tinyint NOT NULL);
    INSERT INTO @extExpected (TableName, TargetId, Operation)
    SELECT t.name, OBJECT_ID(N'dbo.' + QUOTENAME(t.name), N'U'), p.operation
    FROM (VALUES
        (N'Orders'), (N'CargoCarriers'), (N'CargoShipments'), (N'CargoReturnCodes'),
        (N'CustomerLedgerEntries'), (N'CatalogExtensions'), (N'ApiProviderProfiles')
    ) AS t(name)
    CROSS JOIN (VALUES (@extFilter), (@extAfterInsert), (@extAfterUpdate)) AS p(operation);

    DECLARE @extPredicates nvarchar(max);
    SELECT @extPredicates = STRING_AGG(
        CONVERT(nvarchar(max), N'ADD ' + CASE WHEN e.Operation = @extFilter THEN N'FILTER' ELSE N'BLOCK' END
            + N' PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.' + QUOTENAME(e.TableName)
            + CASE e.Operation WHEN @extAfterInsert THEN N' AFTER INSERT' WHEN @extAfterUpdate THEN N' AFTER UPDATE' ELSE N'' END), N', ')
        WITHIN GROUP (ORDER BY e.TableName, e.Operation)
    FROM @extExpected e
    WHERE e.TargetId IS NOT NULL
      AND NOT EXISTS (
        SELECT 1 FROM sys.security_predicates p
        WHERE p.object_id = @extPolicyId AND p.target_object_id = e.TargetId
          AND ((e.Operation = @extFilter AND p.predicate_type = 0) OR (p.predicate_type = 1 AND p.operation = e.Operation)));

    IF @extPredicates IS NOT NULL
    BEGIN
        DECLARE @extDdl nvarchar(max) = N'ALTER SECURITY POLICY dbo.TenantIsolation ' + @extPredicates + N';';
        EXEC sys.sp_executesql @extDdl;
    END;
END;

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 9)
    INSERT dbo.SchemaInfo (Version, Description)
    VALUES (9, N'ApiProviderProfiles ve ek modül tabloları satır düzeyi güvenliği');

COMMIT TRANSACTION;
GO

IF COL_LENGTH(N'dbo.Invoices', N'CustomerTitle') IS NULL
    ALTER TABLE dbo.Invoices ADD CustomerTitle AS CAST(JSON_VALUE(ContentJson, '$.customer.title') AS nvarchar(250)) PERSISTED;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Invoices_List' AND object_id = OBJECT_ID(N'dbo.Invoices'))
    CREATE INDEX IX_Invoices_List ON dbo.Invoices (TenantId, IssueDate DESC, ClusterKey DESC)
        INCLUDE (Status, DocumentType, TypeCode, CustomerTaxId, CustomerTitle, DocumentNumber, DraftNumber, CreatedBy, PayableAmount, Currency);
GO

IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Invoices_TenantDate' AND object_id = OBJECT_ID(N'dbo.Invoices'))
    DROP INDEX IX_Invoices_TenantDate ON dbo.Invoices;
GO

IF (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID()) = 0
BEGIN
    BEGIN TRY
        ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH NO_WAIT;
    END TRY
    BEGIN CATCH
        THROW 51060, N'READ_COMMITTED_SNAPSHOT acilamadi. Uygulamayi ve diger baglantilari kapatin, ALTER DATABASE yetkisiyle betigi yeniden calistirin.', 1;
    END CATCH;
END;
GO

IF (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID()) = 1
   AND NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 10)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (10, N'Fatura listesi sütunu ve dizini');
GO

IF COL_LENGTH(N'dbo.Invoices', N'GibConnectionJson') IS NULL
    ALTER TABLE dbo.Invoices ADD GibConnectionJson nvarchar(1000) NULL;
GO

IF COL_LENGTH(N'dbo.Tenants', N'EArsivInternetPrefix') IS NULL
    ALTER TABLE dbo.Tenants ADD EArsivInternetPrefix char(3) NULL;
GO

IF OBJECT_ID(N'dbo.EArchiveReports', N'U') IS NULL
    CREATE TABLE dbo.EArchiveReports (
        Id                uniqueidentifier  NOT NULL CONSTRAINT PK_EArchiveReports PRIMARY KEY, -- raporNo ve GİB paket kimliği
        TenantId          uniqueidentifier  NOT NULL CONSTRAINT FK_EArchiveReports_Tenants REFERENCES dbo.Tenants (Id),
        PeriodDate        date              NOT NULL,
        SectionNo         int               NOT NULL,
        TaxId             varchar(11)       NOT NULL,
        Status            varchar(20)       NOT NULL CONSTRAINT CK_EArchiveReports_Status CHECK (Status IN ('Preparing','Ready','Sending','Unknown','Processing','Accepted','Rejected')),
        ConnectionJson    nvarchar(1000)    NOT NULL,
        InvoiceCount      int               NOT NULL,
        CancellationCount int               NOT NULL,
        ObjectionCount    int               NOT NULL,
        PackageSha256     char(64)          NULL,
        VaultSequence     int               NULL,
        SignedAt          datetimeoffset(7) NULL,
        SentAt            datetimeoffset(7) NULL,
        CompletedAt       datetimeoffset(7) NULL,
        GibCode           int               NULL,
        GibMessage        nvarchar(1000)    NULL,
        LastError         nvarchar(2000)    NULL,
        AttemptCount      int               NOT NULL CONSTRAINT DF_EArchiveReports_Attempts DEFAULT (0),
        NextAttemptAt     datetimeoffset(7) NULL,
        CreatedBy         nvarchar(100)     NOT NULL,
        CreatedAt         datetimeoffset(7) NOT NULL,
        UpdatedAt         datetimeoffset(7) NOT NULL,
        RowVersion        rowversion        NOT NULL,
        CONSTRAINT UQ_EArchiveReports_Section UNIQUE (TenantId, PeriodDate, SectionNo)
    );
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EArchiveReports_Open' AND object_id = OBJECT_ID(N'dbo.EArchiveReports'))
    CREATE INDEX IX_EArchiveReports_Open ON dbo.EArchiveReports (NextAttemptAt) INCLUDE (TenantId, Status) WHERE NextAttemptAt IS NOT NULL;
GO

IF OBJECT_ID(N'dbo.EArchiveReportItems', N'U') IS NULL
    CREATE TABLE dbo.EArchiveReportItems (
        Id         bigint           NOT NULL IDENTITY(1,1) CONSTRAINT PK_EArchiveReportItems PRIMARY KEY,
        TenantId   uniqueidentifier NOT NULL,
        ReportId   uniqueidentifier NOT NULL CONSTRAINT FK_EArchiveReportItems_Reports REFERENCES dbo.EArchiveReports (Id),
        Kind       varchar(12)      NOT NULL CONSTRAINT CK_EArchiveReportItems_Kind CHECK (Kind IN ('Invoice','Cancellation','Objection')),
        InvoiceId  uniqueidentifier NOT NULL CONSTRAINT FK_EArchiveReportItems_Invoices REFERENCES dbo.Invoices (Id),
        ActionId   uniqueidentifier NULL CONSTRAINT FK_EArchiveReportItems_Actions REFERENCES dbo.InvoiceActions (Id),
        IsActive   bit              NOT NULL CONSTRAINT DF_EArchiveReportItems_Active DEFAULT (1)
    );
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_EArchiveReportItems_Active' AND object_id = OBJECT_ID(N'dbo.EArchiveReportItems'))
    CREATE UNIQUE INDEX UX_EArchiveReportItems_Active ON dbo.EArchiveReportItems (TenantId, InvoiceId, Kind, ActionId) WHERE IsActive = 1;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EArchiveReportItems_Report' AND object_id = OBJECT_ID(N'dbo.EArchiveReportItems'))
    CREATE INDEX IX_EArchiveReportItems_Report ON dbo.EArchiveReportItems (ReportId);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_InvoiceActions_Created' AND object_id = OBJECT_ID(N'dbo.InvoiceActions'))
    CREATE INDEX IX_InvoiceActions_Created ON dbo.InvoiceActions (TenantId, CreatedAt) INCLUDE (InvoiceId, Kind, Method, Status);
GO

CREATE OR ALTER TRIGGER dbo.TR_EArchiveReports_NoDelete ON dbo.EArchiveReports INSTEAD OF DELETE AS
    THROW 51004, N'e-Arşiv raporu kayıtları silinemez.', 1;
GO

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
GO

DECLARE @reportPolicyId int = OBJECT_ID(N'dbo.TenantIsolation', N'SP');
IF @reportPolicyId IS NOT NULL
BEGIN
    DECLARE @reportPredicates nvarchar(max);
    SELECT @reportPredicates = STRING_AGG(
        CONVERT(nvarchar(max), N'ADD ' + CASE WHEN p.operation = 255 THEN N'FILTER' ELSE N'BLOCK' END
            + N' PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.' + QUOTENAME(t.name)
            + CASE p.operation WHEN 1 THEN N' AFTER INSERT' WHEN 2 THEN N' AFTER UPDATE' ELSE N'' END), N', ')
    FROM (VALUES (N'EArchiveReports'), (N'EArchiveReportItems'), (N'GibPortalCredentials')) AS t(name)
    CROSS JOIN (VALUES (255), (1), (2)) AS p(operation)
    WHERE NOT EXISTS (
        SELECT 1 FROM sys.security_predicates s
        WHERE s.object_id = @reportPolicyId AND s.target_object_id = OBJECT_ID(N'dbo.' + QUOTENAME(t.name), N'U')
          AND ((p.operation = 255 AND s.predicate_type = 0) OR (s.predicate_type = 1 AND s.operation = p.operation)));
    IF @reportPredicates IS NOT NULL
    BEGIN
        DECLARE @reportDdl nvarchar(max) = N'ALTER SECURITY POLICY dbo.TenantIsolation ' + @reportPredicates + N';';
        EXEC sys.sp_executesql @reportDdl;
    END;
END;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 11)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (11, N'e-Arşiv raporları, GİB bağlantı kaydı ve internet satış serisi');
GO

IF OBJECT_ID(N'dbo.SigningPolicies', N'U') IS NULL
    CREATE TABLE dbo.SigningPolicies (
        TenantId         uniqueidentifier  NOT NULL CONSTRAINT PK_SigningPolicies PRIMARY KEY CONSTRAINT FK_SigningPolicies_Tenants REFERENCES dbo.Tenants (Id),
        Method           varchar(12)       NOT NULL CONSTRAINT CK_SigningPolicies_Method CHECK (Method IN ('Device', 'Server')),
        KeySource        varchar(20)       NULL CONSTRAINT CK_SigningPolicies_Source CHECK (KeySource IN ('WindowsStore', 'Pkcs11')),
        StoreLocation    varchar(20)       NULL,
        ModuleName       nvarchar(100)     NULL,
        Thumbprint       varchar(64)       NULL,
        KeyApprovedBy    nvarchar(200)     NULL,
        KeyApprovedAt    datetimeoffset(7) NULL,
        KeyNoticeDays    int               NULL,
        AutoApprove      bit               NOT NULL CONSTRAINT DF_SigningPolicies_AutoApprove DEFAULT (0),
        AutoApproveLimit decimal(19, 2)    NULL CONSTRAINT CK_SigningPolicies_Limit CHECK (AutoApproveLimit > 0),
        UpdatedBy        nvarchar(200)     NOT NULL,
        UpdatedAt        datetimeoffset(7) NOT NULL,
        CONSTRAINT CK_SigningPolicies_Key CHECK ((KeySource IS NULL AND Thumbprint IS NULL AND Method = 'Device')
            OR (KeySource IS NOT NULL AND Thumbprint IS NOT NULL AND KeyApprovedBy IS NOT NULL AND KeyApprovedAt IS NOT NULL))
    );
GO

IF OBJECT_ID(N'dbo.SigningDevices', N'U') IS NULL
    CREATE TABLE dbo.SigningDevices (
        Id               uniqueidentifier  NOT NULL,
        TenantId         uniqueidentifier  NOT NULL CONSTRAINT FK_SigningDevices_Tenants REFERENCES dbo.Tenants (Id),
        UserId           nvarchar(200)     NOT NULL,
        Name             nvarchar(100)     NOT NULL,
        AppVersion       varchar(40)       NULL,
        CertificatesJson nvarchar(max)     NOT NULL,
        NoticeDays       int               NULL,
        CreatedAt        datetimeoffset(7) NOT NULL,
        LastSeenAt       datetimeoffset(7) NOT NULL,
        RevokedBy        nvarchar(200)     NULL,
        RevokedAt        datetimeoffset(7) NULL,
        CONSTRAINT PK_SigningDevices PRIMARY KEY (TenantId, Id)
    );
GO

IF OBJECT_ID(N'dbo.SigningJobs', N'U') IS NULL
    CREATE TABLE dbo.SigningJobs (
        Id            uniqueidentifier  NOT NULL CONSTRAINT PK_SigningJobs PRIMARY KEY,
        TenantId      uniqueidentifier  NOT NULL CONSTRAINT FK_SigningJobs_Tenants REFERENCES dbo.Tenants (Id),
        InvoiceId     uniqueidentifier  NOT NULL CONSTRAINT FK_SigningJobs_Invoices REFERENCES dbo.Invoices (Id),
        Status        varchar(12)       NOT NULL CONSTRAINT CK_SigningJobs_Status CHECK (Status IN ('Waiting', 'Signing', 'Failed', 'Signed', 'Cancelled')),
        Channel       varchar(20)       NULL,
        Attempts      int               NOT NULL CONSTRAINT DF_SigningJobs_Attempts DEFAULT (0),
        NextAttemptAt datetimeoffset(7) NULL,
        LeaseId       uniqueidentifier  NULL,
        LeaseUntil    datetimeoffset(7) NULL,
        DeviceId      uniqueidentifier  NULL,
        SignerSubject nvarchar(500)     NULL,
        SignedBy      nvarchar(200)     NULL,
        ErrorCode     varchar(80)       NULL,
        Error         nvarchar(1000)    NULL,
        RequestedBy   nvarchar(200)     NOT NULL,
        CreatedAt     datetimeoffset(7) NOT NULL,
        UpdatedAt     datetimeoffset(7) NOT NULL,
        CompletedAt   datetimeoffset(7) NULL
    );
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_SigningJobs_Open' AND object_id = OBJECT_ID(N'dbo.SigningJobs'))
    CREATE UNIQUE INDEX UX_SigningJobs_Open ON dbo.SigningJobs (InvoiceId) WHERE Status IN ('Waiting', 'Signing', 'Failed');
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SigningJobs_Due' AND object_id = OBJECT_ID(N'dbo.SigningJobs'))
    CREATE INDEX IX_SigningJobs_Due ON dbo.SigningJobs (NextAttemptAt) INCLUDE (TenantId, Status, LeaseUntil) WHERE Status IN ('Waiting', 'Signing');
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SigningJobs_Tenant' AND object_id = OBJECT_ID(N'dbo.SigningJobs'))
    CREATE INDEX IX_SigningJobs_Tenant ON dbo.SigningJobs (TenantId, Status, UpdatedAt DESC) INCLUDE (InvoiceId);
GO

DECLARE @signingPolicyId int = OBJECT_ID(N'dbo.TenantIsolation', N'SP');
IF @signingPolicyId IS NOT NULL
BEGIN
    DECLARE @signingPredicates nvarchar(max);
    SELECT @signingPredicates = STRING_AGG(
        CONVERT(nvarchar(max), N'ADD ' + CASE WHEN p.operation = 255 THEN N'FILTER' ELSE N'BLOCK' END
            + N' PREDICATE dbo.fn_TenantAccess(TenantId) ON dbo.' + QUOTENAME(t.name)
            + CASE p.operation WHEN 1 THEN N' AFTER INSERT' WHEN 2 THEN N' AFTER UPDATE' ELSE N'' END), N', ')
    FROM (VALUES (N'SigningPolicies'), (N'SigningDevices'), (N'SigningJobs')) AS t(name)
    CROSS JOIN (VALUES (255), (1), (2)) AS p(operation)
    WHERE NOT EXISTS (
        SELECT 1 FROM sys.security_predicates s
        WHERE s.object_id = @signingPolicyId AND s.target_object_id = OBJECT_ID(N'dbo.' + QUOTENAME(t.name), N'U')
          AND ((p.operation = 255 AND s.predicate_type = 0) OR (s.predicate_type = 1 AND s.operation = p.operation)));
    IF @signingPredicates IS NOT NULL
    BEGIN
        DECLARE @signingDdl nvarchar(max) = N'ALTER SECURITY POLICY dbo.TenantIsolation ' + @signingPredicates + N';';
        EXEC sys.sp_executesql @signingDdl;
    END;
END;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 12)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (12, N'İmza politikaları, imza cihazları ve kalıcı imza kuyruğu');
GO
