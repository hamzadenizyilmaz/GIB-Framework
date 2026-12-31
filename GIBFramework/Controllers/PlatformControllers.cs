using GIBFramework.DAL.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GIBFramework.DAL.TaxOffices;
using GIBFramework.DAL.Tenants;
using GIBFramework.DTOs;
using GIBFramework.Infrastructure.Background;
using GIBFramework.Infrastructure.Providers;
using GIBFramework.Mapper;
using GIBFramework.Models.Audit;
using GIBFramework.Services.Auth;
using GIBFramework.Services.Compliance;
using GIBFramework.Services.Incoming;
using GIBFramework.Services.TaxOffices;

namespace GIBFramework.Controllers;

[ApiController]
[Route("v3/api/tenants")]
[Authorize]
public sealed class TenantsController(ITenantRepository tenants, IAuditTrail audit, ITenantContext context, IClock clock) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<IActionResult> Create([FromBody] CreateTenantRequest request, CancellationToken ct)
    {
        if (!TaxIdentifier.TryParse(request.Profile.TaxId, out _, out var error))
        {
            throw new ValidationFailedException("TENANT_TAX_ID", "Kiracı VKN/TCKN geçersiz.", [error.Message]);
        }
        if (IsReservedOrDuplicatePrefix(request.EFaturaPrefix, request.EArsivPrefix, request.EArsivInternetPrefix))
            throw new ValidationFailedException("TENANT_PREFIX", "e-Fatura, e-Arşiv ve internet satış serileri birbirinden farklı olmalı; TSL ve GİB Portal'a ayrılan GIB birim kodu kullanılamaz.", []);

        var tenant = request.ToTenant(clock.UtcNow);
        await tenants.CreateAsync(tenant, ct);
        await audit.AppendActorAsync(tenant.Id, new AuditEntry("TENANT_CREATED", "Tenant", tenant.Id.ToString(), Data: new { tenant.Name }), ct);
        return CreatedAtAction(nameof(Current), null, tenant);
    }

    [HttpGet]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await tenants.ListAsync(ct));

    [HttpPut("current")]
    [HttpPost("current/update")]
    [Authorize(Policy = Policies.CompanyManage)]
    public async Task<IActionResult> UpdateCurrent([FromBody] UpdateCompanyRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = await tenants.GetAsync(context.RequireTenant(), ct) ?? throw new NotFoundException("Firma bulunamadı.");
        var internetPrefix = request.ResolveInternetPrefix(tenant.EArsivInternetPrefix);
        if (IsReservedOrDuplicatePrefix(request.EFaturaPrefix, request.EArsivPrefix, internetPrefix))
        {
            throw new ValidationFailedException("TENANT_PREFIX", "e-Fatura, e-Arşiv ve internet satış serileri birbirinden farklı olmalı; TSL ve GİB Portal'a ayrılan GIB birim kodu kullanılamaz.", []);
        }

        var p = tenant.Profile;
        var taxId = new string([.. (request.TaxId ?? string.Empty).Where(char.IsAsciiDigit)]);
        if (taxId.Length > 0 && taxId != p.TaxId)
        {
            if (!User.IsInRole(Roles.PlatformSuperAdmin))
                throw new ForbiddenOperationException("TENANT_TAX_ID_PLATFORM_ONLY", "VKN/TCKN bilgisini yalnızca platform yöneticisi değiştirebilir.");
            if (!TaxIdentifier.TryParse(taxId, out _, out var taxError))
                throw new ValidationFailedException(taxError.Code, taxError.Message, []);
            if (await tenants.HasIssuedInvoicesAsync(tenant.Id, ct))
                throw new ValidationFailedException("TENANT_TAX_ID_LOCKED", "Numara almış fatura bulunduğu için VKN/TCKN değiştirilemez. Yeni VKN için yeni firma oluşturun.", []);
            p.TaxId = taxId;
        }

        p.Kind = request.Kind ?? (p.TaxId.Length == 11 ? PartyKind.NaturalPerson : PartyKind.LegalEntity);
        if (p.Kind == PartyKind.NaturalPerson && p.TaxId.Length != 11)
            throw new ValidationFailedException("TENANT_KIND", "Gerçek kişi için 11 haneli TCKN gereklidir.", []);
        if (p.Kind == PartyKind.LegalEntity && p.TaxId.Length != 10)
            throw new ValidationFailedException("TENANT_KIND", "Tüzel kişi için 10 haneli VKN gereklidir.", []);
        p.FirstName = request.FirstName is null ? p.FirstName : CustomersController.Clean(request.FirstName);
        p.FamilyName = request.FamilyName is null ? p.FamilyName : CustomersController.Clean(request.FamilyName);
        if (p.Kind == PartyKind.NaturalPerson && (string.IsNullOrWhiteSpace(p.FirstName) || string.IsNullOrWhiteSpace(p.FamilyName)))
            throw new ValidationFailedException("TENANT_PERSON_NAME", "Gerçek kişi (şahıs) firmalarda ad ve soyad zorunludur.", []);
        p.Country = string.IsNullOrWhiteSpace(request.Country) ? p.Country : request.Country.Trim();
        p.Alias = request.Alias is null ? p.Alias : CustomersController.Clean(request.Alias);
        tenant.Name = request.Name.Trim();
        p.Title = request.Title.Trim();
        p.Regime = request.Regime;
        p.TaxOffice = request.TaxOffice.Trim();
        p.Neighborhood = CustomersController.Clean(request.Neighborhood);
        p.Street = CustomersController.Clean(request.Street);
        p.BuildingNumber = CustomersController.Clean(request.BuildingNumber);
        p.District = CustomersController.Clean(request.District);
        p.City = request.City.Trim();
        p.PostalCode = CustomersController.Clean(request.PostalCode);
        p.Email = CustomersController.Clean(request.Email);
        p.Phone = CustomersController.Clean(request.Phone);
        p.Fax = request.Fax is null ? p.Fax : CustomersController.Clean(request.Fax);
        p.Website = request.ClearWebsite ? null : request.Website is null ? p.Website : CustomersController.Clean(request.Website);
        p.TradeRegistryNumber = request.TradeRegistryNumber is null ? p.TradeRegistryNumber : CustomersController.Clean(request.TradeRegistryNumber);
        p.MersisNumber = request.MersisNumber is null ? p.MersisNumber : CustomersController.Clean(request.MersisNumber);
        p.IsEFaturaRegistered = request.IsEFaturaRegistered;
        p.IsEArchiveRegistered = request.IsEArchiveRegistered;
        tenant.EFaturaPrefix = request.EFaturaPrefix;
        tenant.EArsivPrefix = request.EArsivPrefix;
        tenant.EArsivInternetPrefix = internetPrefix;
        await tenants.UpdateAsync(tenant, ct);
        await audit.AppendActorAsync(tenant.Id, new AuditEntry("TENANT_UPDATED", "Tenant", tenant.Id.ToString(), Data:
            new { tenant.Name, p.TaxId, tenant.EFaturaPrefix, tenant.EArsivPrefix, tenant.EArsivInternetPrefix }), ct);
        return Ok(tenant);
    }

    [HttpGet("current/sequences")]
    public async Task<IActionResult> Sequences(CancellationToken ct) => Ok(await tenants.SequencesAsync(context.RequireTenant(), ct));

    [HttpGet("current")]
    public async Task<IActionResult> Current(CancellationToken ct) =>
        await tenants.GetAsync(context.RequireTenant(), ct) is { } tenant ? Ok(tenant) : NotFound();

    private static bool IsReservedOrDuplicatePrefix(params string?[] prefixes)
    {
        var used = prefixes.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim().ToUpperInvariant()).ToArray();
        return used.Any(p => p is "TSL" or "GIB") || used.Distinct(StringComparer.Ordinal).Count() != used.Length;
    }
}

[ApiController]
[Route("v3/api/taxpayers")]
[Authorize]
public sealed class TaxpayersController(ICustomerRepository customers, ITenantContext context, EFaturaDirectory directory, ITenantRepository tenants) : ControllerBase
{
    [HttpPost("identifiers/validate")]
    public IActionResult Validate([FromBody] TaxIdRequest request) =>
        TaxIdentifier.TryParse(request.Value, out var id, out var error)
            ? Ok(new { valid = true, type = id.Type, masked = id.Masked() })
            : Ok(new { valid = false, error = error.Code, message = error.Message });

    [HttpGet("{taxId}")]
    [Authorize(Policy = Policies.InvoiceCreate)]
    public async Task<IActionResult> Lookup(string taxId, CancellationToken ct)
    {
        if (!TaxIdentifier.TryParse(taxId, out _, out var error))
        {
            throw new ValidationFailedException(error.Code, error.Message, []);
        }

        taxId = taxId.Trim();
        var tenantId = context.RequireTenant();
        var card = await customers.GetByTaxIdAsync(tenantId, taxId, ct);
        var registration = directory.Resolve(taxId, card is { IsActive: true, IsEFaturaRegistered: true });
        var seller = (await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.")).Profile;
        var channel = registration.Registered
            ? seller.IsEFaturaRegistered ? EDocumentType.EFatura : EDocumentType.Undetermined
            : seller.IsEArchiveRegistered ? EDocumentType.EArsiv : EDocumentType.Undetermined;
        return Ok(new
        {
            taxId,
            inSystem = card is not null,
            isEFaturaRegistered = registration.Registered,
            documentType = channel,
            registration.Source,
            registration.AsOf,
            registration.Aliases,
            title = registration.Title,
            customer = card,
        });
    }
}

[ApiController]
[Route("v3/api/tax-offices")]
[Authorize]
public sealed class TaxOfficesController(ITaxOfficeRepository repository, TaxOfficeImportService imports, IClock clock) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] string? q, [FromQuery] DateOnly? date, [FromQuery] int take = 20, CancellationToken ct = default) =>
        Ok(await repository.SearchAsync(q ?? string.Empty, date ?? clock.TurkeyToday, take, ct));

    [HttpPost("imports")]
    [Authorize(Policy = Policies.TaxOfficeManage)]
    [RequestSizeLimit(30 * 1024 * 1024)]
    public async Task<IActionResult> Import(IFormFile file, [FromForm] Uri sourceUrl, [FromForm] DateOnly? publishedAt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(file);
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var result = await imports.ImportAsync(buffer.ToArray(), file.FileName, sourceUrl, publishedAt, ct);
        return Ok(new { snapshot = result.Stored.Snapshot, diff = result.Stored.Diff, records = result.Stored.Records.Count, result.Warnings });
    }

    [HttpGet("imports/{id:guid}")]
    [Authorize(Policy = Policies.TaxOfficeManage)]
    public async Task<IActionResult> GetImport(Guid id, CancellationToken ct) =>
        await repository.GetSnapshotAsync(id, ct) is { } s ? Ok(s) : NotFound();

    [HttpPost("imports/{id:guid}/approve")]
    [Authorize(Policy = Policies.TaxOfficeManage)]
    public async Task<IActionResult> Approve(Guid id, [FromBody] ApproveSnapshotRequest request, CancellationToken ct) =>
        Ok(await imports.ApproveAsync(id, request.EffectiveFrom, ct));
}

[ApiController]
[Route("v3/api/incoming-invoices")]
[Authorize(Policy = Policies.IncomingManage)]
public sealed class IncomingInvoicesController(IncomingInvoiceService service) : ControllerBase
{
    [HttpPost]
    [Consumes("application/xml", "text/xml")]
    [RequestSizeLimit(IncomingInvoiceService.MaxBytes)]
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, ct);
        var incoming = await service.ReceiveAsync(buffer.ToArray(), "Api", ct);
        return CreatedAtAction(nameof(Get), new { id = incoming.Id }, incoming);
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int take = 50, CancellationToken ct = default) => Ok(await service.ListAsync(take, ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await service.GetAsync(id, ct));

    [HttpPost("{id:guid}/decision")]
    public async Task<IActionResult> Decide(Guid id, [FromBody] IncomingDecisionRequest request, CancellationToken ct) =>
        Ok(await service.DecideAsync(id, request.Accept, ct));
}

[ApiController]
[Route("v3/api/audit")]
[Authorize(Policy = Policies.AuditRead)]
public sealed class AuditController(IAuditTrail audit, ITenantContext context) : ControllerBase
{
    private Guid AuditTenant(bool platform)
    {
        if (platform && !User.IsInRole(Roles.PlatformSuperAdmin))
            throw new ForbiddenOperationException("AUDIT_PLATFORM_SCOPE", "Platform kayıtlarını yalnızca platform yöneticisi görebilir.");

        return platform || (context.TenantId is null && User.IsInRole(Roles.PlatformSuperAdmin)) ? Guid.Empty : context.RequireTenant();
    }

    [HttpGet("events")]
    public async Task<IActionResult> Events([FromQuery] string? entityId, [FromQuery] string? userId, [FromQuery] string? action,
        [FromQuery] string? role, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? until, [FromQuery] string? result,
        [FromQuery] int take = 100, [FromQuery] long? before = null, [FromQuery] bool platform = false, CancellationToken ct = default) =>
        Ok(await audit.ListAsync(AuditTenant(platform), entityId, take, before, ct, userId, action, role, from, until, result));

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] string format = "xlsx", [FromQuery] string? entityId = null, [FromQuery] string? userId = null,
        [FromQuery] string? action = null, [FromQuery] string? role = null, [FromQuery] DateTimeOffset? from = null, [FromQuery] DateTimeOffset? until = null,
        [FromQuery] string? result = null, [FromQuery] bool platform = false, CancellationToken ct = default)
    {
        var items = await audit.ListAsync(AuditTenant(platform), entityId, 2000, null, ct, userId, action, role, from, until, result);
        string[] headers = ["#", "Zaman", "Kullanıcı", "İşlem", "Nesne", "Kayıt Kimliği", "Sonuç", "IP Adresi"];
        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var pdfRows = items.Select(e => (IReadOnlyList<string>)
            [
                e.Sequence.ToString(),
                TurkeyTime.ToTurkey(e.TimestampUtc).ToString("dd.MM.yyyy HH:mm:ss"),
                e.UserId ?? "-",
                e.Action,
                e.EntityType,
                e.EntityId ?? "-",
                e.Result,
                e.Ip ?? "-",
            ]).ToList();
            return File(Services.Documents.ExportService.BuildTablePdf("Denetim İzi & Kullanıcı İşlem Raporu", $"{items.Count} kayıt", headers, pdfRows),
                "application/pdf", "denetim-izi.pdf");
        }

        var xlsxRows = items.Select(e => (IReadOnlyList<object?>)
        [
            e.Sequence,
            e.TimestampUtc,
            e.UserId ?? "-",
            e.Action,
            e.EntityType,
            e.EntityId ?? "-",
            e.Result,
            e.Ip ?? "-",
        ]).ToList();
        return File(Services.Documents.ExportService.BuildXlsx("Denetim İzi", headers, xlsxRows),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "denetim-izi.xlsx");
    }

    [HttpGet("verify")]
    public async Task<IActionResult> Verify([FromQuery] bool platform, CancellationToken ct) => Ok(await audit.VerifyAsync(AuditTenant(platform), ct));
}

[ApiController]
[Route("v3/api")]
[Authorize]
public sealed class DocumentsController(
    ISigningCertificateProvider certificates,
    Services.Signing.WebSigningSessionStore webSigning,
    ITenantContext context,
    IClock clock) : ControllerBase
{
    [HttpGet("document-numbers/{value}")]
    public IActionResult ParseNumber(string value) =>
        DocumentNumber.TryParse(value, out var n)
            ? Ok(new { valid = true, prefix = n.Value.Prefix, year = n.Value.Year, sequence = n.Value.Sequence })
            : Ok(new { valid = false });

    [HttpGet("document-lifecycle")]
    public IActionResult Lifecycle() =>
        Ok(Enum.GetValues<DocumentStatus>().ToDictionary(s => s.ToString(), DocumentLifecycle.AllowedFrom));

    [HttpGet("certificates/current")]
    public async Task<IActionResult> Certificate([FromServices] ITenantRepository tenants, CancellationToken ct)
    {
        try
        {
            if (context.TenantId is { } tenantId && !string.IsNullOrWhiteSpace(context.UserId))
            {
                var web = webSigning.GetStatus(tenantId, context.UserId, null);
                if (web.Connected)
                {
                    return Ok(new
                    {
                        configured = true,
                        mode = web.Mode ?? nameof(SigningMode.WindowsStore),
                        source = web.Source,
                        subject = web.Subject,
                        issuer = web.Issuer,
                        serialNumber = web.SerialNumber,
                        thumbprint = web.Thumbprint,
                        validFrom = web.ValidFrom,
                        validTo = web.ValidTo,
                        expired = web.Expired ?? false,
                        daysLeft = web.DaysLeft ?? 0,
                    });
                }
            }

            var cert = certificates.GetSigningCertificate();
            var taxId = context.TenantId is { } current ? (await tenants.GetAsync(current, ct))?.Profile.TaxId : null;
            if (!Services.Signing.WebSigningSessionStore.IsServerCertificateVisible(certificates.Mode, cert, taxId, User.IsInRole(Roles.PlatformSuperAdmin)))
            {
                return Ok(new { configured = false, mode = certificates.Mode, code = "SIGN_CERT_TAXID_MISMATCH", title = "Sunucunun varsayılan sertifikası bu firmaya ait değil." });
            }

            return Ok(new
            {
                configured = true,
                mode = certificates.Mode,
                cert.Subject,
                cert.Issuer,
                cert.SerialNumber,
                cert.Thumbprint,
                validFrom = cert.NotBefore,
                validTo = cert.NotAfter,
                expired = cert.NotAfter.ToUniversalTime() <= clock.UtcNow.UtcDateTime,
                daysLeft = CertificateExpiryMonitor.DaysLeft(cert.NotAfter, clock.UtcNow),
            });
        }
        catch (DomainException ex)
        {
            return Ok(new { configured = false, mode = certificates.Mode, code = ex.Code, title = ex.Message });
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            return Ok(new { configured = false, mode = certificates.Mode, code = "CERTIFICATE_NOT_CONFIGURED", title = ex.Message });
        }
    }
}

#if DEBUG
[ApiController]
[Route("v3/api/dev")]
[AllowAnonymous]
public sealed class DevAuthController(TokenService tokens, JwtOptions options, IHostEnvironment environment) : ControllerBase
{
    [HttpPost("token")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
    public IActionResult Token([FromBody] DevTokenRequest request)
    {
        if (!environment.IsDevelopment() || !options.DevTokenEnabled)
        {
            return NotFound();
        }

        return Ok(new DevTokenResponse(tokens.Issue(request.UserId, request.TenantId, request.Roles), "Bearer", request.Roles));
    }
}
#endif
