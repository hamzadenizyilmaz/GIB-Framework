/* ============================================================================
   GIB Framework — Kapsamlı Güncelleme Betiği (v4/v5/v6/v7/v8 -> v7.5.5 (Tam Güncelleme))
   Bu betik idempotenttir: birden fazla kez güvenle çalıştırılabilir.
   Ön koşul: Temel tablolar (Tenants, Users, Invoices, AuditEvents) mevcut olmalıdır.
   Yetki  : DB'de ALTER ANY SECURITY POLICY yetkisi (TenantIsolation politikası için).
   ============================================================================ */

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

IF OBJECT_ID(N'dbo.SchemaInfo', N'U') IS NULL
    OR OBJECT_ID(N'dbo.Tenants', N'U') IS NULL
    OR OBJECT_ID(N'dbo.Users', N'U') IS NULL
    OR OBJECT_ID(N'dbo.Invoices', N'U') IS NULL
    OR OBJECT_ID(N'dbo.AuditEvents', N'U') IS NULL
    THROW 51180, N'Temel GIB Framework veritabanı şeması bulunamadı. Önce GIBFramework-Install-v7.5.5.sql ile tam kurulum yapın.', 1;
GO

IF ISNULL(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'ALTER ANY SECURITY POLICY'), 0) <> 1
    THROW 51050, N'Satır düzeyi güvenlik (TenantIsolation) güncellemesi için ALTER ANY SECURITY POLICY yetkisi gerekir. Yetkili bir veritabanı yöneticisi ile çalıştırın.', 1;
GO

IF (SELECT compatibility_level FROM sys.databases WHERE database_id = DB_ID()) < 130
    THROW 51162, N'Denetim ve güvenlik politikaları için veritabanı uyumluluk seviyesi en az SQL Server 2016 (130) olmalıdır.', 1;
GO

BEGIN TRANSACTION;

DECLARE @lockPre int;
EXEC @lockPre = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = N'Exclusive',
    @LockOwner = N'Transaction', @LockTimeout = 15000;
IF @lockPre < 0 THROW 51052, N'Şema yükseltme kilidi alınamadı.', 1;

IF COL_LENGTH(N'dbo.Users', N'Phone') IS NULL
    ALTER TABLE dbo.Users ADD Phone varchar(20) NULL;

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
END;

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
END;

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
END;

IF OBJECT_ID(N'dbo.OutboxEvents', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.OutboxEvents (
        Id          bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_OutboxEvents PRIMARY KEY,
        TenantId    uniqueidentifier     NULL,
        EventType   varchar(60)          NOT NULL,
        EntityType  varchar(40)          NOT NULL,
        EntityId    varchar(64)          NOT NULL,
        PayloadJson nvarchar(max)        NOT NULL,
        CreatedAt   datetimeoffset(7)    NOT NULL,
        ProcessedAt datetimeoffset(7)    NULL,
        Attempts    int                  NOT NULL CONSTRAINT DF_OutboxEvents_Attempts DEFAULT (0),
        LastError   nvarchar(2000)       NULL
    );
    CREATE INDEX IX_OutboxEvents_Pending ON dbo.OutboxEvents (Id) WHERE ProcessedAt IS NULL;
END;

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
END;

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
END;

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
END;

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
END;

COMMIT TRANSACTION;
GO

BEGIN TRANSACTION;

DECLARE @lockV5 int;
EXEC @lockV5 = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = N'Exclusive',
    @LockOwner = N'Transaction', @LockTimeout = 15000;
IF @lockV5 < 0 THROW 51052, N'Şema 5 yükseltme kilidi alınamadı.', 1;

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
    THROW 51054, N'Firma satır güvenliği için gereken bir tablo bulunamadi.', 1;

IF EXISTS (
    SELECT 1 FROM @expected e
    JOIN sys.security_predicates p ON p.object_id = @policyId AND p.target_object_id = e.TargetId
        AND ((e.Operation = @filter AND p.predicate_type = 0) OR (p.predicate_type = 1 AND p.operation = e.Operation))
    WHERE p.predicate_definition <> N'([dbo].[fn_TenantAccess]([TenantId]))')
    THROW 51053, N'Mevcut firma satır güvenliği tanımı beklenen tanımla uyuşmuyor.', 1;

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

BEGIN TRANSACTION;

DECLARE @lockV6 int;
EXEC @lockV6 = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lockV6 < 0 THROW 51163, N'Şema 6 yükseltme kilidi alınamadı.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.AuditEvents') AND name = N'IX_AuditEvents_Tenant_User_Sequence')
    CREATE INDEX IX_AuditEvents_Tenant_User_Sequence ON dbo.AuditEvents (TenantId, UserId, Sequence DESC);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.AuditEvents') AND name = N'IX_AuditEvents_Tenant_Action_Sequence')
    CREATE INDEX IX_AuditEvents_Tenant_Action_Sequence ON dbo.AuditEvents (TenantId, Action, Sequence DESC);

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 6)
    INSERT dbo.SchemaInfo (Version, Description) VALUES (6, N'Denetim izinde kullanıcı ve işlem sorgusu indeksleri');

COMMIT TRANSACTION;
GO

BEGIN TRANSACTION;

DECLARE @lockV7 int;
EXEC @lockV7 = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lockV7 < 0 THROW 51171, N'Şema 7 yükseltme kilidi alınamadı.', 1;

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

BEGIN TRANSACTION;

DECLARE @lockV8 int;
EXEC @lockV8 = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lockV8 < 0 THROW 51181, N'Şema 8 yükseltme kilidi alınamadı.', 1;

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
END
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

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 8)
    INSERT dbo.SchemaInfo (Version, Description)
    VALUES (8, N'v6.2.0: Kargo, Siparişler, Raporlar, Cari/Stok Ekleri, Yedekleme ve Gelişmiş Güvenlik tabloları');

COMMIT TRANSACTION;
GO

/* ============================================================================
   6. ESKİ / GEREKSİZ KARGO KAYITLARININ TEMİZLENMESİ VE KATALOG GÜNCELLEMESİ
   - Kaldırılan 13 kargo firması ve eski takma kodlar (MngKargo vb.) silinir.
   - Kaldırılan firmalara ait fatura/sipariş dışı test gönderileri, iade kodları
     ve hiçbir belgede kullanılmamış senkronize cari kartları temizlenir.
   - Kalan 11 resmi kargo firmasının unvan/VKN/API adresleri güncellenir.
   ============================================================================ */
BEGIN TRANSACTION;

DECLARE @lockCleanup int;
EXEC @lockCleanup = sys.sp_getapplock @Resource = N'GIBFramework.SchemaUpgrade', @LockMode = N'Exclusive',
    @LockOwner = N'Transaction', @LockTimeout = 15000;
IF @lockCleanup < 0 THROW 51182, N'Temizlik kilidi alınamadı.', 1;

EXEC sys.sp_set_session_context @key = N'SystemContext', @value = 1, @read_only = 0;

IF OBJECT_ID(N'dbo.CargoCarriers', N'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo WHERE Version = 11)
BEGIN
    UPDATE m
    SET m.Code = 'DhlEcommerce',
        m.UpdatedAt = SYSDATETIMEOFFSET()
    FROM dbo.CargoCarriers m
    WHERE m.Code = 'MngKargo'
      AND NOT EXISTS (
          SELECT 1 FROM dbo.CargoCarriers d
          WHERE d.TenantId = m.TenantId AND d.Code = 'DhlEcommerce'
      );

    DECLARE @ObsoleteSyncedCustomers TABLE (
        TenantId   uniqueidentifier NOT NULL,
        CustomerId uniqueidentifier NOT NULL
    );

    INSERT INTO @ObsoleteSyncedCustomers (TenantId, CustomerId)
    SELECT DISTINCT c.TenantId, c.SyncedCustomerId
    FROM dbo.CargoCarriers c
    WHERE c.SyncedCustomerId IS NOT NULL
      AND c.Code NOT IN (
          'Kargonomi', 'Navlungo', 'ArasKargo', 'DhlEcommerce', 'YurticiKargo',
          'UpsKargo', 'KolayGelsin', 'PttKargo', 'SuratKargo', 'HepsiJet'
      );

    -- NOT: Tarihsel dbo.CargoShipments ve dbo.CargoReturnCodes kayıtları mali bütünlük ve denetim için KORUNUR; silinmez.

    DELETE FROM dbo.CargoCarriers
    WHERE Code NOT IN (
        'Kargonomi', 'Navlungo', 'ArasKargo', 'DhlEcommerce', 'YurticiKargo',
        'UpsKargo', 'KolayGelsin', 'PttKargo', 'SuratKargo', 'HepsiJet'
    );

    IF OBJECT_ID(N'dbo.Customers', N'U') IS NOT NULL
    BEGIN
        DELETE cu
        FROM dbo.Customers cu
        INNER JOIN @ObsoleteSyncedCustomers obs
            ON obs.CustomerId = cu.Id AND obs.TenantId = cu.TenantId
        WHERE NOT EXISTS (SELECT 1 FROM dbo.CargoCarriers cc WHERE cc.SyncedCustomerId = cu.Id)
          AND NOT EXISTS (SELECT 1 FROM dbo.Invoices inv WHERE inv.TenantId = cu.TenantId AND inv.CustomerTaxId = cu.TaxId)
          AND (OBJECT_ID(N'dbo.Orders', N'U') IS NULL OR NOT EXISTS (SELECT 1 FROM dbo.Orders ord WHERE ord.TenantId = cu.TenantId AND (ord.CustomerId = cu.Id OR ord.CustomerTaxId = cu.TaxId)))
          AND (OBJECT_ID(N'dbo.CustomerLedgerEntries', N'U') IS NULL OR NOT EXISTS (SELECT 1 FROM dbo.CustomerLedgerEntries led WHERE led.TenantId = cu.TenantId AND (led.CustomerId = cu.Id OR led.CustomerTaxId = cu.TaxId)));
    END;

    UPDATE cc
    SET cc.BrandName  = v.BrandName,
        cc.LegalTitle = v.LegalTitle,
        cc.TaxOffice  = v.TaxOffice,
        cc.TaxId      = v.TaxId,
        cc.Website    = v.Website,
        cc.IsAggregator = v.IsAggregator,
        cc.ApiBaseUrl = CASE
            WHEN cc.ApiBaseUrl IS NULL OR LTRIM(RTRIM(cc.ApiBaseUrl)) = N''
                 OR cc.ApiBaseUrl LIKE N'%api.mngkargo.com.tr%'
                 OR cc.ApiBaseUrl LIKE N'%api.navlungo.com%'
                 OR cc.ApiBaseUrl LIKE N'%api.suratkargo.com.tr%'
                 OR cc.ApiBaseUrl LIKE N'%integration.hepsijet.com%'
                 OR cc.ApiBaseUrl LIKE N'%kargotakip.ptt.gov.tr%'
                 OR cc.ApiBaseUrl LIKE N'%onlinetools.ups.com%'
                 OR cc.ApiBaseUrl LIKE N'%yurticikargo.com%'
                 OR cc.ApiBaseUrl LIKE N'%kargonomi.com.tr%'
            THEN v.ApiBaseUrl
            ELSE cc.ApiBaseUrl
        END,
        cc.UpdatedAt = SYSDATETIMEOFFSET()
    FROM dbo.CargoCarriers cc
    INNER JOIN (VALUES
        ('Kargonomi',    N'Kargonomi',                   N'Kargonomi Kargo Aracılık Hizmetleri A.Ş.',          NULL,                                  NULL,         N'https://www.kargonomi.com.tr',    N'https://app.kargonomi.com.tr/api/v1',                                                     1),
        ('Navlungo',     N'Navlungo',                    N'Navlungo Lojistik ve Teknoloji A.Ş.',               N'Pendik Vergi Dairesi',               '6300954627', N'https://www.navlungo.com',        N'https://domestic-api.navlungo.com/v2.1',                                                  1),
        ('ArasKargo',    N'Aras Kargo',                  N'Aras Kargo Yurt İçi Yurt Dışı Taşımacılık A.Ş.',    N'Büyük Mükellefler Vergi Dairesi',    '0720039666', N'https://www.araskargo.com.tr',    N'https://customerapi.araskargo.com.tr',                                                    0),
        ('DhlEcommerce', N'DHL eCommerce / MNG Kargo',   N'MNG Kargo Yurtiçi ve Yurtdışı Taşımacılık A.Ş.',   N'Büyük Mükellefler Vergi Dairesi',    '6080712084', N'https://www.dhlecommerce.com.tr', N'https://api.mngkargo.com.tr/mngapi/api',                                                  0),
        ('YurticiKargo', N'Yurtiçi Kargo',               N'Yurtiçi Kargo Servisi A.Ş.',                        N'Büyük Mükellefler Vergi Dairesi',    '9860008925', N'https://www.yurticikargo.com',    N'https://ws.yurticikargo.com:8443/KOPSWebServices/ShippingOrderDispatcherServices',        0),
        ('UpsKargo',     N'UPS Kargo',                   N'UPS Hızlı Kargo Taşımacılığı A.Ş.',                 N'Büyük Mükellefler Vergi Dairesi',    '9170014856', N'https://www.ups.com/tr',          N'https://onlinetools.ups.com/api',                                                         0),
        ('KolayGelsin',  N'Kolay Gelsin',                N'Kolay Gelsin Dağıtım Hizmetleri A.Ş.',              N'Alemdağ Vergi Dairesi',              '2910804196', N'https://www.kolaygelsin.com',     N'https://api.kolaygelsin.com',                                                             0),
        ('PttKargo',     N'PTT Kargo (PttAVM)',          N'Posta ve Telgraf Teşkilatı Anonim Şirketi (PTT A.Ş.)', N'Ankara Kurumlar Vergi Dairesi',   '7320068060', N'https://www.ptt.gov.tr',          N'https://shipment.pttavm.com/api/v1',                                                      0),
        ('SuratKargo',   N'Sürat Kargo',                 N'Port Kargo ve Lojistik A.Ş.',                       N'Üsküdar Vergi Dairesi',              '7321640262', N'https://www.suratkargo.com.tr',   N'https://api02.suratkargo.com.tr',                                                         0),
        ('HepsiJet',     N'hepsiJET',                    N'D Fast Dağıtım Hizmetleri ve Lojistik A.Ş.',        N'Kağıthane Vergi Dairesi',            '2650701090', N'https://www.hepsijet.com',        N'https://integration.hepsijet.com',                                                        0)
    ) AS v(Code, BrandName, LegalTitle, TaxOffice, TaxId, Website, ApiBaseUrl, IsAggregator)
        ON cc.Code = v.Code;

    UPDATE k
    SET k.IsDefault = 1
    FROM dbo.CargoCarriers k
    WHERE k.Code = 'Kargonomi'
      AND NOT EXISTS (
          SELECT 1 FROM dbo.CargoCarriers x
          WHERE x.TenantId = k.TenantId AND x.IsDefault = 1
      );
END;

IF OBJECT_ID(N'dbo.SecurityIpBans', N'U') IS NOT NULL
    DELETE FROM dbo.SecurityIpBans
    WHERE IsPermanent = 0
      AND BannedUntilUtc IS NOT NULL
      AND BannedUntilUtc < DATEADD(day, -30, SYSDATETIMEOFFSET());

IF OBJECT_ID(N'dbo.PasswordResetIntake', N'U') IS NOT NULL
    DELETE FROM dbo.PasswordResetIntake
    WHERE RequestedAt < DATEADD(day, -90, SYSDATETIMEOFFSET());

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

EXEC sys.sp_set_session_context @key = N'SystemContext', @value = 0, @read_only = 0;

COMMIT TRANSACTION;
GO

/* ============================================================================
   7. İMZASIZ GİB PORTAL TASLAĞI SİLME / YENİDEN DÜZENLEME TETİKLEYİCİ GÜNCELLEMESİ
   - İmzalanmamış (SignedXmlSha256 IS NULL) ve taslak/imza aşamasındaki belgelerde
     GİB Portal taslağı silindiğinde geçici portal Belge No / ETTN temizlenebilir.
   - İmzalandıktan sonra ETTN, Belge No, özet ve içerik kesinlikle değiştirilemez.
   ============================================================================ */
IF OBJECT_ID(N'dbo.Invoices', N'U') IS NOT NULL
BEGIN
    EXEC(N'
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
                        OR d.Status NOT IN (''Draft'',''Validating'',''Validated'',''AwaitingApproval'',''Approved'',''Signing'')))
               OR (d.DocumentNumber IS NOT NULL
                   AND (d.SignedXmlSha256 IS NOT NULL
                        OR d.Status NOT IN (''Draft'',''Validating'',''Validated'',''AwaitingApproval'',''Approved'',''Signing''))
                   AND (i.DocumentNumber IS NULL OR i.DocumentNumber <> d.DocumentNumber))
               OR (d.DraftNumber IS NOT NULL AND (i.DraftNumber IS NULL OR i.DraftNumber <> d.DraftNumber))
               OR (d.SignedXmlSha256 IS NOT NULL AND (i.SignedXmlSha256 IS NULL OR i.SignedXmlSha256 <> d.SignedXmlSha256))
               OR (d.Status NOT IN (''Draft'',''Validating'',''Validated'',''AwaitingApproval'',''Approved'',''Signing'')
                   AND (i.ContentJson <> d.ContentJson OR ISNULL(i.DecisionJson, N'''') <> ISNULL(d.DecisionJson, N''''))))
            THROW 51002, N''İmzalanmış mali belgenin içeriği, ETTN''''si veya belge numarası değiştirilemez.'', 1;
    END');
END;
GO

SET XACT_ABORT ON;
BEGIN TRANSACTION;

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
