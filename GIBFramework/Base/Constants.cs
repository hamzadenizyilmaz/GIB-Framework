namespace GIBFramework.Base;

public sealed record RoleDefinition(string Code, string Label, string Group, int Rank, string Description);

public sealed record PolicyDefinition(string Code, string Label, string Group);

public static class Roles
{
    public const string Accountant = nameof(Accountant);
    public const string AccountingManager = nameof(AccountingManager);
    public const string ApiClient = nameof(ApiClient);
    public const string ArchiveAuditor = nameof(ArchiveAuditor);
    public const string CompanyAdmin = nameof(CompanyAdmin);
    public const string ComplianceOfficer = nameof(ComplianceOfficer);
    public const string IntegratorManager = nameof(IntegratorManager);
    public const string InvoiceApprover = nameof(InvoiceApprover);
    public const string InvoiceCreator = nameof(InvoiceCreator);
    public const string InvoiceSigner = nameof(InvoiceSigner);
    public const string PlatformSuperAdmin = nameof(PlatformSuperAdmin);
    public const string ReadOnlyAuditor = nameof(ReadOnlyAuditor);
    public const string SecurityOfficer = nameof(SecurityOfficer);
    public const string TenantOwner = nameof(TenantOwner);

    public static IReadOnlyList<RoleDefinition> Catalog { get; } =
    [
        new(PlatformSuperAdmin, "Platform yöneticisi", "Platform", 100, "Tüm firmalar, firma sahipleri ve duyurular."),
        new(TenantOwner, "Genel Müdür / CEO", "Yönetim", 90, "Tüm firma, fatura, entegrasyon, mevzuat ve sistem ayarları yetkileri."),
        new(CompanyAdmin, "Firma yöneticisi", "Yönetim", 80, "Kullanıcılar, firma profili ve ayarlar."),
        new(AccountingManager, "Muhasebe müdürü", "Muhasebe", 70, "Fatura oluşturma ve onay (kendi faturası dahil), iptal, GİB portalı."),
        new(SecurityOfficer, "Güvenlik sorumlusu", "Denetim", 60, "Denetim izi ve güvenlik kayıtları."),
        new(ComplianceOfficer, "Uyum sorumlusu", "Denetim", 60, "Mevzuat kuralları, vergi daireleri, denetim izi."),
        new(InvoiceApprover, "Onay yetkilisi", "Fatura", 50, "Başkasının hazırladığı faturayı onaylar veya reddeder."),
        new(InvoiceSigner, "İmza yetkilisi", "Fatura", 50, "Mali mühür / GİB imzası ve gönderim."),
        new(IntegratorManager, "Entegrasyon yöneticisi", "Fatura", 50, "Gönderim, durum sorgulama ve yeniden deneme."),
        new(Accountant, "Muhasebeci", "Muhasebe", 40, "Fatura, cari ve ürün kayıtları, gelen faturalar."),
        new(InvoiceCreator, "Fatura hazırlayan", "Fatura", 30, "Taslak fatura, cari ve ürün kayıtları."),
        new(ArchiveAuditor, "Arşiv denetçisi", "Denetim", 20, "Faturaları ve denetim izini görüntüler."),
        new(ReadOnlyAuditor, "Salt okunur denetçi", "Denetim", 10, "Yalnızca görüntüleme."),
        new(ApiClient, "API istemcisi", "Entegrasyon", 10, "Üçüncü taraf uygulama: fatura okuma/oluşturma, gelen fatura."),
    ];

    public static IReadOnlyList<string> All { get; } = [.. Catalog.Select(r => r.Code)];

    public static int Rank(string role) => Catalog.FirstOrDefault(r => r.Code == role)?.Rank ?? 0;

    public static int MaxRank(IEnumerable<string> roles) => roles.Select(Rank).DefaultIfEmpty(0).Max();
}

public static class Policies
{
    public const string ApiKeyManage = nameof(ApiKeyManage);
    public const string AuditRead = nameof(AuditRead);
    public const string BackupManage = nameof(BackupManage);
    public const string CargoManage = nameof(CargoManage);
    public const string CargoRead = nameof(CargoRead);
    public const string CatalogManage = nameof(CatalogManage);
    public const string CompanyManage = nameof(CompanyManage);
    public const string ComplianceManage = nameof(ComplianceManage);
    public const string RuleApprove = nameof(RuleApprove);
    public const string GibPortal = nameof(GibPortal);
    public const string IncomingManage = nameof(IncomingManage);
    public const string IntegrationManage = nameof(IntegrationManage);
    public const string IpAccessManage = nameof(IpAccessManage);
    public const string InvoiceApprove = nameof(InvoiceApprove);
    public const string InvoiceCancel = nameof(InvoiceCancel);
    public const string InvoiceCreate = nameof(InvoiceCreate);
    public const string InvoiceRead = nameof(InvoiceRead);
    public const string InvoiceFullDocument = nameof(InvoiceFullDocument);
    public const string InvoiceSign = nameof(InvoiceSign);
    public const string InvoiceTransmit = nameof(InvoiceTransmit);
    public const string MessagingManage = nameof(MessagingManage);
    public const string OrderManage = nameof(OrderManage);
    public const string OrderRead = nameof(OrderRead);
    public const string PlatformAdmin = nameof(PlatformAdmin);
    public const string ReportExport = nameof(ReportExport);
    public const string ReportRead = nameof(ReportRead);
    public const string SecurityManage = nameof(SecurityManage);
    public const string SettingsManage = nameof(SettingsManage);
    public const string SystemRead = nameof(SystemRead);
    public const string TaxOfficeManage = nameof(TaxOfficeManage);
    public const string UserManage = nameof(UserManage);

    public static IReadOnlyList<PolicyDefinition> Catalog { get; } =
    [
        new(InvoiceRead, "Faturaları görüntüleme", "Fatura"),
        new(InvoiceFullDocument, "Faturanın tamamını görüntüleme ve indirme", "Fatura"),
        new(InvoiceCreate, "Fatura oluşturma", "Fatura"),
        new(InvoiceApprove, "Fatura onaylama", "Fatura"),
        new(InvoiceSign, "Fatura imzalama", "Fatura"),
        new(InvoiceTransmit, "Gönderim ve durum sorgulama", "Fatura"),
        new(InvoiceCancel, "İptal ve itiraz", "Fatura"),
        new(IncomingManage, "Gelen faturalar", "Fatura"),
        new(OrderRead, "Siparişleri görüntüleme", "Sipariş"),
        new(OrderManage, "Sipariş oluşturma, düzenleme, fatura ve iade işlemleri", "Sipariş"),
        new(CargoRead, "Kargo gönderilerini ve hareketlerini görüntüleme", "Kargo"),
        new(CargoManage, "Kargo oluşturma, etiket, iade kodu ve entegrasyon ayarları", "Kargo"),
        new(ReportRead, "Satış, finans, stok, kargo ve fatura raporlarını görüntüleme", "Rapor"),
        new(ReportExport, "Raporları Excel ve PDF olarak dışa aktarma", "Rapor"),
        new(GibPortal, "GİB e-Arşiv Portal", "GİB"),
        new(CatalogManage, "Cari ve ürün kayıtları", "Kayıtlar"),
        new(SettingsManage, "Fatura ayarları", "Ayarlar"),
        new(CompanyManage, "Firma profili ve numaralandırma", "Ayarlar"),
        new(UserManage, "Kullanıcı ve rol yönetimi", "Ayarlar"),
        new(ApiKeyManage, "API anahtarları", "Ayarlar"),
        new(IntegrationManage, "Entegrasyonlar (e-ticaret, WHMCS, WiseCP, webhook)", "Ayarlar"),
        new(MessagingManage, "E-posta / SMS ayarları ve şablonları", "Ayarlar"),
        new(SecurityManage, "Güvenlik politikası ve IP yasakları", "Ayarlar"),
        new(IpAccessManage, "IP erişim kuralları", "Ayarlar"),
        new(BackupManage, "Sistem yedekleme ve geri yükleme", "Ayarlar"),
        new(SystemRead, "Sistem durumu", "Ayarlar"),
        new(AuditRead, "Denetim izi", "Denetim"),
        new(ComplianceManage, "Mevzuat kaynak izleme", "Denetim"),
        new(RuleApprove, "Mevzuat kurallarını inceleme ve onaylama (iki kişi)", "Denetim"),
        new(TaxOfficeManage, "Vergi dairesi listesi", "Denetim"),
        new(PlatformAdmin, "Platform yönetimi", "Platform"),
    ];

    public static IReadOnlyDictionary<string, string[]> Map { get; } = new Dictionary<string, string[]>
    {
        [ApiKeyManage] = [Roles.TenantOwner],
        [AuditRead] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.SecurityOfficer, Roles.ComplianceOfficer, Roles.ArchiveAuditor, Roles.ReadOnlyAuditor],
        [BackupManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner],
        [CargoManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.IntegratorManager, Roles.AccountingManager, Roles.InvoiceCreator],
        [CargoRead] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.IntegratorManager, Roles.AccountingManager, Roles.Accountant, Roles.InvoiceCreator, Roles.ReadOnlyAuditor],
        [CatalogManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.AccountingManager, Roles.Accountant, Roles.InvoiceCreator, Roles.ApiClient],
        [CompanyManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin],
        [ComplianceManage] = [Roles.TenantOwner, Roles.ComplianceOfficer],
        [RuleApprove] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.ComplianceOfficer],
        [GibPortal] = [Roles.TenantOwner, Roles.AccountingManager, Roles.InvoiceSigner],
        [IncomingManage] = [Roles.TenantOwner, Roles.AccountingManager, Roles.Accountant, Roles.ApiClient],
        [IntegrationManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.IntegratorManager],
        [IpAccessManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner],
        [InvoiceApprove] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.AccountingManager, Roles.InvoiceApprover],
        [InvoiceCancel] = [Roles.TenantOwner, Roles.CompanyAdmin, Roles.AccountingManager],
        [InvoiceCreate] = [Roles.TenantOwner, Roles.AccountingManager, Roles.Accountant, Roles.InvoiceCreator, Roles.ApiClient],
        [InvoiceFullDocument] =
        [
            Roles.TenantOwner, Roles.CompanyAdmin, Roles.AccountingManager, Roles.Accountant,
            Roles.InvoiceCreator, Roles.InvoiceApprover, Roles.InvoiceSigner, Roles.ApiClient,
        ],
        [InvoiceRead] =
        [
            Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.AccountingManager, Roles.SecurityOfficer, Roles.ComplianceOfficer, Roles.InvoiceApprover,
            Roles.InvoiceSigner, Roles.IntegratorManager, Roles.Accountant, Roles.InvoiceCreator, Roles.ArchiveAuditor, Roles.ReadOnlyAuditor, Roles.ApiClient,
        ],
        [InvoiceSign] = [Roles.TenantOwner, Roles.InvoiceSigner],
        [InvoiceTransmit] = [Roles.TenantOwner, Roles.InvoiceSigner, Roles.IntegratorManager],
        [MessagingManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin],
        [OrderManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.AccountingManager, Roles.Accountant, Roles.InvoiceCreator, Roles.IntegratorManager, Roles.ApiClient],
        [OrderRead] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.AccountingManager, Roles.Accountant, Roles.InvoiceCreator, Roles.IntegratorManager, Roles.ArchiveAuditor, Roles.ReadOnlyAuditor, Roles.ApiClient],
        [PlatformAdmin] = [Roles.PlatformSuperAdmin, Roles.TenantOwner],
        [ReportExport] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.AccountingManager, Roles.Accountant, Roles.SecurityOfficer, Roles.ArchiveAuditor],
        [ReportRead] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.AccountingManager, Roles.Accountant, Roles.SecurityOfficer, Roles.ComplianceOfficer, Roles.ArchiveAuditor, Roles.ReadOnlyAuditor],
        [SecurityManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.SecurityOfficer],
        [SettingsManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.AccountingManager],
        [SystemRead] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin, Roles.SecurityOfficer],
        [TaxOfficeManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.ComplianceOfficer],
        [UserManage] = [Roles.PlatformSuperAdmin, Roles.TenantOwner, Roles.CompanyAdmin],
    };
}

public static class GibFrameworkClaims
{
    public const string TenantId = "tenant_id";
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Role = "role";
}

public static class GibFrameworkHeaders
{
    public const string CorrelationId = "X-Correlation-Id";
    public const string TenantId = "X-Tenant-Id";
    public const string IdempotencyKey = "Idempotency-Key";
}
