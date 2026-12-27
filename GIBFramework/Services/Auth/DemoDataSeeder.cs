using Microsoft.AspNetCore.Identity;
using GIBFramework.DAL.Identity;
using GIBFramework.DAL.Tenants;
using GIBFramework.Models.Identity;
using GIBFramework.Models.Tenancy;

namespace GIBFramework.Services.Auth;

public sealed class DemoOptions
{
    public const string Section = "Demo";

    public bool Enabled { get; set; }

    public string Password { get; set; } = string.Empty;

    /// <summary>Tanıtım sitesi: giriş ekranındaki düğme, parola sormadan yalnız örnek veri içeren tanıtım firmasını açar.</summary>
    public bool PublicLogin { get; set; }

    /// <summary>Tanıtım girişi açık bir demo ortamında açılışta atanır; ayar dosyasından okunmaz.</summary>
    internal Guid? VisitorTenantId { get; set; }

    /// <summary>Ziyaretçi tek başına olduğu için dört göz kuralı yalnız tanıtım firmasında aranmaz.</summary>
    internal bool IsVisitorTenant(Guid? tenantId) => tenantId is not null && tenantId == VisitorTenantId;
}

public sealed partial class DemoDataSeeder(
    ITenantRepository tenants,
    IUserRepository users,
    IPasswordHasher<UserAccount> hasher,
    DemoOptions options,
    IHostEnvironment environment,
    IClock clock,
    ILogger<DemoDataSeeder> logger)
{
    public const string TenantTaxId = "1234567890";

    /// <summary>Ziyaretçilerin girdiği firma. Demo firmasından ayrıdır; oradaki kayıtlar ziyaretçilere görünmez.</summary>
    public const string VisitorTenantTaxId = "0000000001";
    public const string VisitorUserCode = "demo";

    /// <summary>Fatura akışının tamamı; kullanıcı, ayar, entegrasyon, kargo tanımı ve platform yetkisi içermez.</summary>
    private static readonly string[] VisitorRoles =
        [Roles.Accountant, Roles.InvoiceApprover, Roles.InvoiceSigner, Roles.ReadOnlyAuditor];

    internal static bool IsDemoHost(IHostEnvironment host) =>
        host.IsDevelopment() || host.IsEnvironment(Base.Extensions.ServiceCollectionExtensions.DemoEnvironment);

    private static readonly (string UserCode, string DisplayName, string[] Roles, bool PlatformScope)[] DemoUsers =
    [
        ("platform", "Platform Yöneticisi", [Roles.PlatformSuperAdmin], true),
        ("yonetici", "Genel Müdür", [Roles.TenantOwner], false),
        ("firmaadmin", "Firma Yöneticisi", [Roles.CompanyAdmin], false),
        ("onay", "Muhasebe Müdürü", [Roles.AccountingManager], false),
        ("muhasebe", "Muhasebe Uzmanı", [Roles.Accountant, Roles.InvoiceCreator], false),
        ("imza", "İmza Yetkilisi", [Roles.InvoiceSigner, Roles.IntegratorManager], false),
        ("denetci", "Denetçi", [Roles.ArchiveAuditor, Roles.ReadOnlyAuditor], false),
    ];

    public async Task EnsureAsync(CancellationToken ct)
    {
        if (!options.Enabled || !IsDemoHost(environment) || string.IsNullOrWhiteSpace(options.Password))
        {
            return;
        }

        var now = clock.UtcNow;
        var tenant = (await tenants.ListAsync(ct)).FirstOrDefault(t => t.Profile.TaxId == TenantTaxId);
        if (tenant is null)
        {
            tenant = new Tenant
            {
                Id = Guid.CreateVersion7(now),
                Name = "Demo Yazılım A.Ş.",
                EFaturaPrefix = "DEF",
                EArsivPrefix = "DEA",
                IsActive = true,
                CreatedAt = now,
                Profile = new InvoiceParty
                {
                    TaxId = TenantTaxId,
                    Kind = PartyKind.LegalEntity,
                    Regime = BookkeepingRegime.Bilanco,
                    Title = "Demo Yazılım Anonim Şirketi",
                    TaxOffice = "Kadıköy",
                    Street = "Bağdat Caddesi",
                    BuildingNumber = "100",
                    District = "Kadıköy",
                    City = "İstanbul",
                    PostalCode = "34710",
                    Email = "fatura@demo.local",
                    IsEFaturaRegistered = true,
                    IsEArchiveRegistered = true,
                },
            };
            await tenants.CreateAsync(tenant, ct);
            Log.TenantCreated(logger, tenant.Name, tenant.Id);
        }

        foreach (var (userCode, displayName, roles, platformScope) in DemoUsers)
        {
            var targetTenantId = platformScope ? (Guid?)null : tenant.Id;
            if (await users.FindByCodeAsync(userCode, ct) is { } existing)
            {
                if (existing.TenantId == targetTenantId && (!existing.Roles.Order().SequenceEqual(roles.Order()) || existing.DisplayName != displayName))
                {
                    existing.Roles = [.. roles];
                    existing.DisplayName = displayName;
                    existing.SecurityStamp = Guid.NewGuid();
                    existing.UpdatedAt = now;
                    await users.UpdateAsync(existing, ct);
                }

                continue;
            }

            var user = new UserAccount
            {
                Id = Guid.CreateVersion7(now),
                TenantId = targetTenantId,
                UserCode = UserRepository.Normalize(userCode),
                DisplayName = displayName,
                Roles = [.. roles],
                IsActive = true,
                MustChangePassword = false,
                SecurityStamp = Guid.NewGuid(),
                CreatedAt = now,
                UpdatedAt = now,
            };
            user.PasswordHash = hasher.HashPassword(user, options.Password);
            await users.InsertAsync(user, ct);
            Log.UserCreated(logger, user.UserCode);
        }

        if (options.PublicLogin)
        {
            await EnsureVisitorAsync(ct);
        }
    }

    /// <summary>Tanıtım girişi açıksa ziyaretçi hesabını, değilse null döndürür.</summary>
    public async Task<UserAccount?> FindVisitorAsync(CancellationToken ct)
    {
        if (options.VisitorTenantId is not { } tenantId
            || await users.FindByCodeAsync(VisitorUserCode, ct) is not { IsActive: true } user
            || user.TenantId != tenantId)
        {
            return null;
        }

        return await tenants.GetAsync(tenantId, ct) is { IsActive: true } ? user : null;
    }

    private async Task EnsureVisitorAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var tenant = (await tenants.ListAsync(ct)).FirstOrDefault(t => t.Profile.TaxId == VisitorTenantTaxId);
        if (tenant is null)
        {
            tenant = new Tenant
            {
                Id = Guid.CreateVersion7(now),
                Name = "Örnek Ticaret A.Ş. (Tanıtım)",
                EFaturaPrefix = "TNF",
                EArsivPrefix = "TNA",
                IsActive = true,
                CreatedAt = now,
                Profile = new InvoiceParty
                {
                    TaxId = VisitorTenantTaxId,
                    Kind = PartyKind.LegalEntity,
                    Regime = BookkeepingRegime.Bilanco,
                    Title = "Örnek Ticaret Anonim Şirketi",
                    TaxOffice = "Kadıköy",
                    Street = "Örnek Caddesi",
                    BuildingNumber = "1",
                    District = "Kadıköy",
                    City = "İstanbul",
                    PostalCode = "34710",
                    Email = "ornek@demo.local",
                    IsEFaturaRegistered = true,
                    IsEArchiveRegistered = true,
                },
            };
            await tenants.CreateAsync(tenant, ct);
            Log.TenantCreated(logger, tenant.Name, tenant.Id);
        }

        options.VisitorTenantId = tenant.Id;
        if (await users.FindByCodeAsync(VisitorUserCode, ct) is { } existing)
        {
            if (existing.TenantId == tenant.Id && !existing.Roles.Order().SequenceEqual(VisitorRoles.Order()))
            {
                existing.Roles = [.. VisitorRoles];
                existing.SecurityStamp = Guid.NewGuid();
                existing.UpdatedAt = now;
                await users.UpdateAsync(existing, ct);
            }

            return;
        }

        var visitor = new UserAccount
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenant.Id,
            UserCode = UserRepository.Normalize(VisitorUserCode),
            DisplayName = "Tanıtım Ziyaretçisi",
            Roles = [.. VisitorRoles],
            IsActive = true,
            MustChangePassword = false,
            SecurityStamp = Guid.NewGuid(),
            CreatedAt = now,
            UpdatedAt = now,
        };
        // Parola rastgeledir ve saklanmaz; bu hesaba yalnız tanıtım düğmesiyle girilir.
        visitor.PasswordHash = hasher.HashPassword(visitor, Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
        await users.InsertAsync(visitor, ct);
        Log.UserCreated(logger, visitor.UserCode);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Demo firma oluşturuldu: {Name} ({TenantId})")]
        public static partial void TenantCreated(ILogger logger, string name, Guid tenantId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Demo kullanıcı oluşturuldu: {UserCode}")]
        public static partial void UserCreated(ILogger logger, string userCode);
    }
}
