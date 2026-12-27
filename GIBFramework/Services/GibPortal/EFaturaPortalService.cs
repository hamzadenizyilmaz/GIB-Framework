using System.Globalization;
using System.Text;
using System.Text.Json;
using GIBFramework.DAL;
using GIBFramework.DAL.GibPortal;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.GibPortal;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Evidence;
using GIBFramework.Services.Compliance;
using GIBFramework.Services.Invoices;

namespace GIBFramework.Services.GibPortal;

public sealed record EFaturaSignParams(
    Guid InvoiceId,
    string Uuid,
    string? DocumentNumber,
    string KullaniciId,
    string ServerBase,
    string DocType,
    string XmlData0,
    string TestSign,
    bool AlreadyApproved,
    string? ApprovalStatus,
    GibPortalEnvironment Environment);

public sealed record EFaturaPortalStatus(
    bool Connected,
    GibPortalEnvironment? Environment,
    string? PortalTaxId,
    string? PortalTitle,
    string? PortalUserCode,
    DateTimeOffset? ConnectedAt,
    bool Enabled,
    bool Registered,
    bool ProductionAllowed,
    string Company,
    string Identifier,
    string? TestLoginUrl,
    string? ProductionLoginUrl,
    bool DirectoryReady,
    DateTimeOffset? AsOf,
    string DirectorySource = "Sandbox",
    int DirectoryUserCount = 0,
    string? ConnectedBy = null,
    string? ConnectedByName = null);

public sealed class EFaturaPortalService(
    EFaturaPortalClient client,
    EFaturaPortalSessionStore sessions,
    GibPortalCredentialRepository credentials,
    EFaturaOptions options,
    EFaturaDirectory directory,
    ITenantRepository tenants,
    InvoiceService invoices,
    IEvidenceVault vault,
    SqlConnectionFactory connections,
    IAuditTrail audit,
    ITenantContext context,
    IHttpContextAccessor httpContextAccessor,
    IClock clock)
{
    public async Task<EFaturaPortalStatus> StatusAsync(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var company = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");
        if (!company.IsActive) throw new ForbiddenOperationException("TENANT_INACTIVE", "Firma etkin değil.");

        var current = sessions.Get(tenantId)?.Session;
        if (current is null)
        {
            var stored = await credentials.GetAsync(tenantId, GibPortalCredentialRepository.ChannelEFatura, ct);
            if (stored is not null)
            {
                current = ToSession(stored);
                if (!string.IsNullOrEmpty(stored.Token))
                {
                    sessions.Save(current, stored.Token);
                }
            }
        }

        var testUrl = options.Enabled
            ? EFaturaOptions.ValidateLoginUrl(options.TestLoginUrl, "test.efatura.gov.tr").AbsoluteUri
            : null;
        var prodUrl = options.Enabled && company.Profile.IsEFaturaRegistered && options.AllowProductionLogin
            ? EFaturaOptions.ValidateLoginUrl(options.ProductionLoginUrl, "portal.efatura.gov.tr").AbsoluteUri
            : null;

        return new EFaturaPortalStatus(
            Connected: current is not null,
            Environment: current?.Environment,
            PortalTaxId: current?.PortalTaxId,
            PortalTitle: current?.PortalTitle,
            PortalUserCode: current?.PortalUserCodeMasked,
            ConnectedAt: current?.ConnectedAt,
            Enabled: options.Enabled,
            Registered: company.Profile.IsEFaturaRegistered,
            ProductionAllowed: options.AllowProductionLogin,
            Company: company.Profile.Title,
            Identifier: MaskTaxId(company.Profile.TaxId),
            TestLoginUrl: testUrl,
            ProductionLoginUrl: prodUrl,
            DirectoryReady: directory.Ready && !directory.Sandbox,
            AsOf: directory.AsOf,
            DirectorySource: directory.ActiveSource,
            DirectoryUserCount: directory.ActiveUserCount,
            ConnectedBy: current?.ConnectedBy ?? current?.OwnerUserId,
            ConnectedByName: current?.ConnectedByName);
    }

    public async Task<EFaturaTestUser> SuggestTestUserAsync(CancellationToken ct)
    {
        if (!options.Enabled)
        {
            throw new ProviderUnavailableException("GİB e-Fatura Portal bağlantısı devre dışı (EFatura:Enabled=false).");
        }

        try
        {
            return await client.SuggestTestUserAsync(ct);
        }
        catch (GibPortalException ex)
        {
            throw new ProviderUnavailableException(ex.Message);
        }
    }

    public async Task<EFaturaPortalStatus> ConnectAsync(GibPortalEnvironment environment, string userCode, string password, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            throw new ProviderUnavailableException("GİB e-Fatura Portal bağlantısı devre dışı (EFatura:Enabled=false).");
        }

        if (environment == GibPortalEnvironment.Production)
        {
            throw new ForbiddenOperationException(
                "EFATURA_PROD_REQUIRES_CERT",
                "Canlı GİB e-Fatura Portalı mali mühür veya e-imza gerektirir; kullanıcı kodu ve şifre yalnızca Test portalında kullanılabilir.");
        }

        if (string.IsNullOrWhiteSpace(userCode) || string.IsNullOrEmpty(password))
        {
            throw new ValidationFailedException("EFATURA_PORTAL_CREDENTIALS", "GİB e-Fatura kullanıcı kodu ve şifre zorunludur.", []);
        }

        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");
        if (!tenant.IsActive) throw new ForbiddenOperationException("TENANT_INACTIVE", "Firma etkin değil.");

        EFaturaLoginResult login;
        try
        {
            login = await client.LoginTestAsync(userCode.Trim(), password, ct);
        }
        catch (GibPortalException ex)
        {
            await AuditAsync("EFATURA_PORTAL_LOGIN_FAILED", tenantId.ToString(), "Failure", new { environment, user = MaskCode(userCode) }, ex.Message, ct);
            throw new ForbiddenOperationException("EFATURA_PORTAL_LOGIN_FAILED", ex.Message);
        }

        var now = clock.UtcNow;
        var actorName = httpContextAccessor.HttpContext?.User.Identity?.Name;
        if (sessions.Get(tenantId) is { } previous)
        {
            sessions.Remove(tenantId);
            await client.LogoutTestAsync(previous.Token, ct);
        }

        await credentials.ReplaceAsync(new StoredPortalCredentialSave(
            TenantId: tenantId,
            Channel: GibPortalCredentialRepository.ChannelEFatura,
            Environment: environment,
            UserCode: login.UserCode,
            Password: password,
            Token: login.Token,
            PortalTaxId: login.TaxId,
            PortalTitle: login.Title,
            ConnectedBy: userId,
            ConnectedByName: actorName,
            ConnectedAt: now), ct);

        sessions.Save(new EFaturaPortalSession(tenantId, userId, environment, login.UserCode, login.TaxId, login.Title, now, userId, actorName), login.Token);
        await AuditAsync("EFATURA_PORTAL_CONNECTED", tenantId.ToString(), "Success", new { environment, user = MaskCode(login.UserCode), portalTaxId = login.TaxId, connectedBy = userId, connectedAt = now }, null, ct);

        // Immediately sync GİB's live INVOICE PK directory when connecting so taxpayer lookups use real GİB data.
        if (!directory.HasVerifiedSnapshot)
        {
            try
            {
                var entries = await client.FetchRegisteredInvoiceUsersAsync(login.Token, ct);
                if (entries.Count > 0)
                {
                    directory.LoadLivePortalSnapshot(entries, clock.UtcNow);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Best-effort auto-sync on connect; user can also trigger SyncDirectoryAsync explicitly.
            }
        }

        return await StatusAsync(ct);
    }

    public async Task<EFaturaPortalStatus> SyncDirectoryAsync(CancellationToken ct)
    {
        var entries = await WithSessionAsync((_, token) => client.FetchRegisteredInvoiceUsersAsync(token, ct), ct);
        directory.LoadLivePortalSnapshot(entries, clock.UtcNow);
        await AuditAsync("EFATURA_PK_DIRECTORY_SYNCED", context.RequireTenant().ToString(), "Success", new { users = directory.ActiveUserCount }, null, ct);
        return await StatusAsync(ct);
    }

    public async Task DisconnectAsync(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        GibPortalEnvironment? env = null;
        if (sessions.Get(tenantId) is { } current)
        {
            env = current.Session.Environment;
            sessions.Remove(tenantId);
            await client.LogoutTestAsync(current.Token, ct);
        }
        else if (await credentials.GetAsync(tenantId, GibPortalCredentialRepository.ChannelEFatura, ct) is { } stored)
        {
            env = stored.Environment;
            if (!string.IsNullOrEmpty(stored.Token))
            {
                await client.LogoutTestAsync(stored.Token, ct);
            }
        }

        await credentials.DeleteAsync(tenantId, GibPortalCredentialRepository.ChannelEFatura, ct);
        if (env is not null)
        {
            await AuditAsync("EFATURA_PORTAL_DISCONNECTED", tenantId.ToString(), "Success", new { Environment = env }, null, ct);
        }
    }

    public async Task<IReadOnlyList<EFaturaPortalDocumentRow>> ListDocumentsAsync(DateOnly from, DateOnly to, bool incoming, CancellationToken ct)
    {
        ValidateRange(from, to);
        return await WithSessionAsync((_, token) => incoming
            ? client.ListIncomingAsync(token, from, to, ct)
            : client.ListOutgoingAsync(token, from, to, ct), ct);
    }

    public async Task<string> GetDocumentHtmlAsync(string uuid, bool incoming, string? docType, CancellationToken ct)
    {
        if (!Guid.TryParse(uuid, out var parsed) || parsed == Guid.Empty)
        {
            throw new ValidationFailedException("EFATURA_UUID", "Geçerli bir fatura ETTN/UUID değeri gereklidir.", []);
        }

        var normalized = parsed.ToString("D").ToUpperInvariant();
        return await WithSessionAsync((_, token) => client.GetDocumentHtmlAsync(token, normalized, incoming, docType, ct), ct);
    }

    public async Task<GibPortalDraftResult> CreateDraftAsync(Guid invoiceId, CancellationToken ct)
    {
        var (session, _) = await RequireSessionAsync(ct);
        await using var invoiceLock = await connections.AcquireTenantLockAsync(session.TenantId, $"invoice-sign:{invoiceId:N}", ct);

        var invoice = await invoices.GetAsync(invoiceId, ct);
        if (invoice.Status != DocumentStatus.Approved)
        {
            throw new DomainException("INVOICE_STATE", $"GİB e-Fatura portalında taslak için fatura onaylı (Approved) olmalıdır (mevcut: {invoice.Status}).");
        }

        if (invoice.DocumentType != EDocumentType.EFatura)
        {
            throw new DomainException("EFATURA_ONLY", "Bu işlem yalnızca e-Fatura belgeleri içindir; e-Arşiv faturalar için GİB e-Arşiv Portal'ı kullanın.");
        }

        await invoices.EnsureCurrentRouteAsync(invoice, ct);
        var day = invoice.IssueDate;

        await using var accountLock = await connections.AcquireTenantLockAsync(session.TenantId, $"efatura-portal:{session.Environment}:{session.PortalTaxId}", ct);
        var before = (await WithSessionAsync((_, tok) => client.ListDraftsAsync(tok, day, day, ct), ct))
            .Select(r => Guid.TryParse(r.Uuid, out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty)
            .ToHashSet();

        var defaults = await WithSessionAsync((_, tok) => client.GetDraftDefaultsAsync(tok, ct), ct);
        var form = BuildEFaturaDraftForm(invoice, defaults);
        await WithSessionAsync(async (_, tok) =>
        {
            await client.CreateDraftAsync(tok, invoice.Customer.TaxId, form, ct);
            return true;
        }, ct);

        EFaturaPortalDocumentRow? created = null;
        for (var poll = 0; poll < 4 && created is null; poll++)
        {
            if (poll > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(750 * poll), ct);
            }

            var drafts = await WithSessionAsync((_, tok) => client.ListDraftsAsync(tok, day, day, ct), ct);
            created = drafts.FirstOrDefault(r =>
                Guid.TryParse(r.Uuid, out var actual) && actual != Guid.Empty
                && !before.Contains(actual)
                && string.Equals(r.CounterpartyTaxId?.Trim(), invoice.Customer.TaxId, StringComparison.Ordinal));
        }

        if (created is null || !Guid.TryParse(created.Uuid, out var ettn))
        {
            throw new ConflictException("EFATURA_PORTAL_DRAFT_RECONCILIATION", "GİB e-Fatura Portal henüz bu taslağı listelemedi. Portal belgelerinden durumu kontrol edin.");
        }

        var draftItems = new List<EvidenceItem>
        {
            new("efatura-draft-form.json", "application/json", JsonDefaults.SerializeToUtf8(form, indented: true)),
            new("efatura-draft-row.json", "application/json", Encoding.UTF8.GetBytes(created.Raw.GetRawText())),
        };
        try
        {
            var draftHtml = await WithSessionAsync((_, tok) => client.GetDocumentHtmlAsync(tok, created.Uuid, incoming: false, invoice.TypeCode.ToString(), ct), ct);
            if (!string.IsNullOrWhiteSpace(draftHtml))
            {
                draftItems.Add(new EvidenceItem("invoice.html", "text/html", Encoding.UTF8.GetBytes(draftHtml)));
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Best-effort draft HTML capture; live GetDocumentHtmlAsync remains available as fallback.
        }

        await vault.StoreAsync(invoice.TenantId, invoice.Id, invoice.IssueDate.Year, "gib-portal-draft",
            draftItems,
            RetentionClass.SpecialIntegratorLog, ct);

        await invoices.BeginExternalIssuanceAsync(
            invoice.Id,
            IssuanceChannel.GibPortal,
            session.Environment,
            ettn,
            created.DocumentNumber,
            $"GİB e-Fatura Portal ({session.Environment}) taslağı: {created.Uuid}",
            new { session.Environment, ettn = created.Uuid, created.DocumentNumber },
            ct);

        await AuditAsync("EFATURA_PORTAL_DRAFT_CREATED", invoice.Id.ToString(), "Success",
            new { session.Environment, ettn = created.Uuid, created.DocumentNumber }, null, ct);

        return new GibPortalDraftResult(ettn, created.DocumentNumber, session.Environment);
    }

    public async Task<EFaturaSignParams> GetSignParamsAsync(Guid invoiceId, CancellationToken ct)
    {
        var (session, _) = await RequireSessionAsync(ct);
        var invoice = await invoices.GetAsync(invoiceId, ct);
        if (invoice.IssuanceChannel != IssuanceChannel.GibPortal || invoice.DocumentType != EDocumentType.EFatura || invoice.Status != DocumentStatus.Signing)
        {
            throw new DomainException("EFATURA_PORTAL_STATE", "Yalnızca GİB e-Fatura Portal taslak aşamasındaki faturalar onaylanabilir.");
        }

        var day = invoice.IssueDate;
        var drafts = await WithSessionAsync((_, tok) => client.ListDraftsAsync(tok, day.AddDays(-1), day.AddDays(1), ct), ct);
        var match = drafts.FirstOrDefault(r => Guid.TryParse(r.Uuid, out var g) && g == invoice.Uuid);
        var exactUuid = match?.Uuid ?? invoice.Uuid.ToString("D").ToUpperInvariant();
        var durum = match?.Raw.ValueKind == JsonValueKind.Object && match.Raw.TryGetProperty("durum", out var dProp) && dProp.ValueKind == JsonValueKind.String
            ? dProp.GetString()?.Trim()
            : match?.Status;
        var approved = !string.IsNullOrWhiteSpace(durum)
            && durum.Contains("Onaylandı", StringComparison.OrdinalIgnoreCase)
            && !durum.Contains("Onaylanmadı", StringComparison.OrdinalIgnoreCase);

        return new EFaturaSignParams(
            InvoiceId: invoice.Id,
            Uuid: exactUuid,
            DocumentNumber: match?.DocumentNumber ?? invoice.DocumentNumber,
            KullaniciId: session.PortalTaxId,
            ServerBase: client.ServerBaseUrl(session.Environment),
            DocType: "fatura",
            XmlData0: $"efatura&EFATURA_FATURA_XML_IMZALA&{exactUuid}",
            TestSign: "false",
            AlreadyApproved: approved,
            ApprovalStatus: durum ?? "Onaylanmadı",
            Environment: session.Environment);
    }

    public async Task<Invoice> SendApprovedDraftAsync(Guid invoiceId, string? note, CancellationToken ct)
    {
        var (session, _) = await RequireSessionAsync(ct);
        await using var invoiceLock = await connections.AcquireTenantLockAsync(session.TenantId, $"invoice-sign:{invoiceId:N}", ct);

        var invoice = await invoices.GetAsync(invoiceId, ct);
        if (invoice.IssuanceChannel != IssuanceChannel.GibPortal || invoice.DocumentType != EDocumentType.EFatura || invoice.Status != DocumentStatus.Signing)
        {
            throw new DomainException("EFATURA_PORTAL_STATE", "Yalnızca GİB e-Fatura Portal taslak aşamasındaki faturalar gönderilebilir.");
        }

        var day = invoice.IssueDate;
        var drafts = await WithSessionAsync((_, tok) => client.ListDraftsAsync(tok, day.AddDays(-1), day.AddDays(1), ct), ct);
        var draftRow = drafts.FirstOrDefault(r => Guid.TryParse(r.Uuid, out var g) && g == invoice.Uuid);
        var exactUuid = draftRow?.Uuid ?? invoice.Uuid.ToString("D").ToUpperInvariant();
        var docNumber = draftRow?.DocumentNumber ?? invoice.DocumentNumber ?? exactUuid;

        var alreadySentOnPortal = false;
        if (draftRow is null)
        {
            var outgoing = await WithSessionAsync((_, tok) => client.ListOutgoingAsync(tok, day.AddDays(-1), day.AddDays(1), ct), ct);
            var sentRow = outgoing.FirstOrDefault(r => Guid.TryParse(r.Uuid, out var g) && g == invoice.Uuid);
            if (sentRow is not null)
            {
                alreadySentOnPortal = true;
                docNumber = sentRow.DocumentNumber ?? docNumber;
            }
            else
            {
                throw new NotFoundException("e-Fatura taslağı GİB e-Fatura Portal'da bulunamadı (silinmiş olabilir).");
            }
        }

        if (!alreadySentOnPortal)
        {
            var durum = draftRow!.Raw.ValueKind == JsonValueKind.Object
                && draftRow.Raw.TryGetProperty("durum", out var dProp) && dProp.ValueKind == JsonValueKind.String
                    ? dProp.GetString()?.Trim()
                    : draftRow.Status;
            var isApproved = !string.IsNullOrWhiteSpace(durum)
                && durum.Contains("Onaylandı", StringComparison.OrdinalIgnoreCase)
                && !durum.Contains("Onaylanmadı", StringComparison.OrdinalIgnoreCase);

            if (!isApproved)
            {
                throw new DomainException(
                    "EFATURA_DRAFT_NOT_APPROVED",
                    "Taslak GİB e-Fatura Portal'da henüz Mali Mühür / E-İmza ile onaylanmadı. Önce 'Mali Mühür ile Onayla' adımını tamamlayın.");
            }

            string alias;
            var profileName = invoice.Profile.ToString();
            if (string.Equals(profileName, "IHRACAT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(profileName, "OZELFATURA", StringComparison.OrdinalIgnoreCase))
            {
                alias = "urn:mail:ihracatpk@gtb.gov.tr";
            }
            else if (string.Equals(profileName, "YOLCUBERABERFATURA", StringComparison.OrdinalIgnoreCase))
            {
                alias = "urn:mail:yolcuberaberpk@gtb.gov.tr";
            }
            else
            {
                var portalAliases = await WithSessionAsync((_, tok) => client.GetRecipientAliasesAsync(tok, invoice.Customer.TaxId, invoice.TypeCode.ToString(), ct), ct);
                alias = (!string.IsNullOrWhiteSpace(invoice.Customer.Alias) && portalAliases.Contains(invoice.Customer.Alias.Trim(), StringComparer.OrdinalIgnoreCase))
                    ? invoice.Customer.Alias.Trim()
                    : portalAliases.FirstOrDefault()
                      ?? invoice.Customer.Alias?.Trim()
                      ?? throw new ValidationFailedException("EFATURA_ALIAS_MISSING", $"Alıcı ({invoice.Customer.TaxId}) için GİB e-Fatura posta kutusu (PK etiketi) bulunamadı.", []);
            }

            await WithSessionAsync(async (_, tok) =>
            {
                await client.SendApprovedDraftAsync(tok, invoice.Customer.TaxId, invoice.Customer.Title, alias, exactUuid, note, ct);
                return true;
            }, ct);
        }

        var items = new List<EvidenceItem>
        {
            new("efatura-portal-sent.json", "application/json", JsonDefaults.SerializeToUtf8(new { session.Environment, ettn = exactUuid, documentNumber = docNumber, alreadySentOnPortal }, indented: true)),
        };
        try
        {
            var html = await WithSessionAsync((_, tok) => client.GetDocumentHtmlAsync(tok, exactUuid, incoming: false, invoice.TypeCode.ToString(), ct), ct);
            if (!string.IsNullOrWhiteSpace(html))
            {
                items.Add(new EvidenceItem("invoice.html", "text/html", Encoding.UTF8.GetBytes(html)));
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Best-effort HTML capture; live GetDocumentHtmlAsync remains available.
        }

        var manifest = await vault.StoreAsync(invoice.TenantId, invoice.Id, invoice.IssueDate.Year, "signed", items, RetentionClass.VukDocument, ct);

        var updated = await invoices.CompleteExternalIssuanceAsync(
            invoice.Id,
            docNumber,
            signedXmlSha256: null,
            signerSubject: $"GİB e-Fatura Portal ({session.PortalTaxId})",
            providerReference: $"GIB-EFATURA-PORTAL:{session.Environment}",
            evidenceVerified: session.Environment == GibPortalEnvironment.Production,
            auditData: new { session.Environment, ettn = exactUuid, documentNumber = docNumber, manifest.ManifestHash, alreadySentOnPortal },
            ct);

        await AuditAsync("EFATURA_PORTAL_SENT", invoice.Id.ToString(), "Success",
            new { session.Environment, ettn = exactUuid, documentNumber = docNumber, alreadySentOnPortal }, null, ct);

        return updated;
    }

    public async Task<Invoice> DeleteDraftAsync(Guid invoiceId, string reason, CancellationToken ct)
    {
        var (session, _) = await RequireSessionAsync(ct);
        await using var invoiceLock = await connections.AcquireTenantLockAsync(session.TenantId, $"invoice-sign:{invoiceId:N}", ct);
        var invoice = await invoices.GetAsync(invoiceId, ct);
        if (invoice.IssuanceChannel != IssuanceChannel.GibPortal || invoice.DocumentType != EDocumentType.EFatura || invoice.Status != DocumentStatus.Signing)
        {
            throw new DomainException("EFATURA_PORTAL_STATE", "Yalnızca GİB e-Fatura Portal taslak aşamasındaki fatura silinebilir.");
        }

        var day = invoice.IssueDate;
        var drafts = await WithSessionAsync((_, tok) => client.ListDraftsAsync(tok, day.AddDays(-1), day, ct), ct);
        var exactUuid = drafts.FirstOrDefault(r => Guid.TryParse(r.Uuid, out var g) && g == invoice.Uuid)?.Uuid
            ?? invoice.Uuid.ToString("D").ToUpperInvariant();

        await WithSessionAsync(async (_, tok) =>
        {
            await client.DeleteDraftAsync(tok, exactUuid, ct);
            return true;
        }, ct);
        await vault.StoreAsync(invoice.TenantId, invoice.Id, invoice.IssueDate.Year, "gib-portal-draft-deleted",
            [new EvidenceItem("deleted.json", "application/json", JsonDefaults.SerializeToUtf8(new { ettn = exactUuid, reason }, indented: false))],
            RetentionClass.SpecialIntegratorLog, ct);

        var updated = await invoices.AbortExternalIssuanceAsync(invoice.Id, $"GİB e-Fatura taslağı silindi: {reason}", ct);
        await AuditAsync("EFATURA_PORTAL_DRAFT_DELETED", invoice.Id.ToString(), "Success", new { ettn = exactUuid, reason }, null, ct);
        return updated;
    }

    public async Task<string> GetInvoiceHtmlAsync(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await invoices.GetAsync(invoiceId, ct);
        return await GetDocumentHtmlAsync(invoice.Uuid.ToString("D"), incoming: false, invoice.TypeCode.ToString(), ct);
    }

    private static Dictionary<string, string> BuildEFaturaDraftForm(Invoice invoice, EFaturaDraftDefaults defaults)
    {
        var c = invoice.Customer;
        var isPerson = c.TaxId.Length == 11;
        var gross = invoice.Lines.Sum(l => Math.Round(l.Quantity * l.UnitPrice, 2, MidpointRounding.AwayFromZero));
        var t = invoice.Totals;
        var currency = string.Equals(invoice.Currency, "TRY", StringComparison.OrdinalIgnoreCase) ? "TRL" : invoice.Currency;
        static string TrMoney(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');

        var lines = invoice.Lines.Select((l, idx) =>
        {
            var lineGross = Math.Round(l.Quantity * l.UnitPrice, 2, MidpointRounding.AwayFromZero);
            var discountRate = lineGross == 0m ? 0m : Math.Round(l.DiscountAmount / lineGross * 100m, 2, MidpointRounding.AwayFromZero);
            return new Dictionary<string, object?>
            {
                ["siraNo"] = idx + 1,
                ["malHizmet"] = l.Name,
                ["miktar"] = l.Quantity,
                ["birim"] = string.IsNullOrWhiteSpace(l.UnitCode) ? "C62" : l.UnitCode,
                ["birimFiyat"] = l.UnitPrice,
                ["fiyat"] = lineGross,
                ["iskontoArttirim"] = "ISKONTO",
                ["iskontoArttirimOrani"] = discountRate,
                ["iskontoArttirimTutari"] = l.DiscountAmount,
                ["iskontoArttirimNedeni"] = string.Empty,
                ["malHizmetTutari"] = l.LineExtensionAmount,
                ["kdvOrani"] = l.VatRate,
                ["kdvTutari"] = l.VatAmount,
            };
        }).ToArray();

        var profile = invoice.Profile is InvoiceProfile.TEMELFATURA or InvoiceProfile.TICARIFATURA
            ? invoice.Profile.ToString()
            : InvoiceProfile.TEMELFATURA.ToString();

        var firstName = isPerson ? (c.FirstName ?? SplitFirst(c.Title)) : string.Empty;
        var lastName = isPerson ? (c.FamilyName ?? SplitLast(c.Title)) : string.Empty;

        return new Dictionary<string, string>
        {
            ["faturaId"] = string.Empty,
            ["sicilNo"] = defaults.SicilNo,
            ["isletmeMerkezi"] = defaults.IsletmeMerkezi,
            ["ettn"] = string.Empty,
            ["ozellestirmeNumarasi"] = string.IsNullOrWhiteSpace(defaults.CustomizationId) ? "TR1.2" : defaults.CustomizationId,
            ["senaryo"] = profile,
            ["faturaTarihi"] = invoice.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            ["faturaZamani"] = invoice.IssueTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            ["faturaTipi"] = invoice.TypeCode.ToString(),
            ["dokumanParaBirimi"] = currency,
            ["dovizKur"] = currency == "TRL" ? "0" : (invoice.ExchangeRate ?? 0m).ToString("0.######", CultureInfo.InvariantCulture).Replace('.', ','),
            ["siparisNumarasi"] = invoice.OrderNumber ?? string.Empty,
            ["siparisTarihi"] = string.Empty,
            ["irsaliyeNumarasi"] = invoice.DespatchNumber ?? string.Empty,
            ["irsaliyeTarihi"] = invoice.DespatchDate is { } dd ? dd.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : string.Empty,
            ["fisNo"] = string.Empty,
            ["fisTarih"] = string.Empty,
            ["fisSaat"] = string.Empty,
            ["fisTipHidden"] = string.Empty,
            ["zRaporNo"] = string.Empty,
            ["okcSeriNo"] = string.Empty,
            ["aliciAra"] = string.Empty,
            ["aliciVknTckn"] = c.TaxId,
            ["aliciUnvani"] = c.Title,
            ["aliciAdi"] = firstName,
            ["aliciSoyadi"] = lastName,
            ["aliciSokak"] = c.Street ?? string.Empty,
            ["aliciBinaAdi"] = string.Empty,
            ["aliciBinaNo"] = c.BuildingNumber ?? string.Empty,
            ["aliciKapiNo"] = string.Empty,
            ["aliciKasaba"] = string.Empty,
            ["aliciSemt"] = string.Join(" / ", new[] { c.Neighborhood, c.District }.Where(s => !string.IsNullOrWhiteSpace(s))),
            ["aliciSehir"] = string.IsNullOrWhiteSpace(c.City) ? "İstanbul" : c.City,
            ["aliciPostaKodu"] = c.PostalCode ?? string.Empty,
            ["aliciUlke"] = string.IsNullOrWhiteSpace(c.Country) ? "Türkiye" : c.Country,
            ["aliciTel"] = c.Phone ?? string.Empty,
            ["aliciFax"] = string.Empty,
            ["aliciEposta"] = c.Email ?? string.Empty,
            ["aliciWebSitesiUri"] = string.Empty,
            ["aliciVergiDairesi"] = c.TaxOffice ?? string.Empty,
            ["yolcuAd"] = string.Empty,
            ["yolcuSoyad"] = string.Empty,
            ["yolcuPasaportNo"] = string.Empty,
            ["yolcuPasaportTarihi"] = "01/01/2015",
            ["komisyonyuzde"] = string.Empty,
            ["navlunyuzde"] = string.Empty,
            ["hammaliyeyuzde"] = string.Empty,
            ["nakliyeyuzde"] = string.Empty,
            ["gelirvergisiyuzde"] = string.Empty,
            ["bagkurtevkifatiyuzde"] = string.Empty,
            ["rusumyuzde"] = string.Empty,
            ["ticaretborsasiyuzde"] = string.Empty,
            ["msfonyuzde"] = string.Empty,
            ["digeryuzde"] = string.Empty,
            ["komisyonkdvyuzde"] = string.Empty,
            ["navlunkdvyuzde"] = string.Empty,
            ["hammaliyekdvyuzde"] = string.Empty,
            ["nakliyekdvyuzde"] = string.Empty,
            ["rusumkdvyuzde"] = string.Empty,
            ["ticaretborsasikdvyuzde"] = string.Empty,
            ["msfonkdvyuzde"] = string.Empty,
            ["digerkdvyuzde"] = string.Empty,
            ["ihracatUnvan"] = string.Empty,
            ["ihracatVKN"] = string.Empty,
            ["ihracatIl"] = string.Empty,
            ["ihracatUlke"] = string.Empty,
            ["kamuUnvan"] = string.Empty,
            ["kamuVKN"] = string.Empty,
            ["kamuIl"] = string.Empty,
            ["kamuUlke"] = string.Empty,
            ["yatirimTesvikNo"] = string.Empty,
            ["yatirimTesvikTarihi"] = string.Empty,
            ["ozelFaturaGumrukKod"] = string.Empty,
            ["ozelFaturaBBTCKN"] = string.Empty,
            ["ozelFaturaBBAdSoyad"] = string.Empty,
            ["ozelFaturaAd"] = string.Empty,
            ["ozelFaturaSoyad"] = string.Empty,
            ["ozelFaturaPasaportNo"] = string.Empty,
            ["ozelFaturaPasaportTarihi"] = "01/01/2015",
            ["ekVergi"] = string.Empty,
            ["malHizmetToplamTutari"] = TrMoney(gross),
            ["toplamIskontoArttirim"] = TrMoney(t.AllowanceTotalAmount),
            ["hesaplananKdv"] = TrMoney(t.VatTotal),
            ["vergilerDahilToplamTutar"] = TrMoney(t.TaxInclusiveAmount),
            ["odenecekTutar"] = TrMoney(t.PayableAmount),
            ["not"] = string.Join(" ", invoice.Notes),
            ["txtIstisnaSebebiHidden"] = string.Empty,
            ["txtMuafiyetSebebiHidden"] = string.Empty,
            ["otvMuafiyetSebebiHidden"] = string.Empty,
            ["konaklamaMuafiyetSebebiHidden"] = string.Empty,
            ["txtIhracKayitliFaturaSebebiHidden"] = string.Empty,
            ["sgkFaturaTipiHidden"] = string.Empty,
            ["sgkMukellefKodu"] = string.Empty,
            ["sgkMukellefAdi"] = string.Empty,
            ["sgkDosyaNo"] = string.Empty,
            ["sgkDonem"] = string.Empty,
            ["iban"] = string.Empty,
            ["malHizmetData"] = JsonSerializer.Serialize(lines),
            ["iadeData"] = "[]",
            ["araciKurumData"] = "[{\"araciKurumCombo\": \"\"}]",
            ["yolcuDetayData"] = "[{\"yolcuAd\": \"\"},{\"yolcuSoyad\": \"\"},{\"yolcuUlke\": \"\"},{\"yolcuPasaportNo\": \"\"},{\"yolcuPasaportTarihi\": \"01/01/2015\"}]",
            ["matrah"] = Math.Round(t.TaxExclusiveAmount, 2, MidpointRounding.AwayFromZero).ToString("0.##", CultureInfo.InvariantCulture),
            ["iskontoArttirim"] = "ISKONTO",
        };
    }

    private static string SplitFirst(string title)
    {
        var parts = title.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? string.Join(' ', parts[..^1]) : title.Trim();
    }

    private static string SplitLast(string title)
    {
        var parts = title.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts[^1] : title.Trim();
    }

    private async Task<(EFaturaPortalSession Session, string Token)> RequireSessionAsync(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        if (sessions.Get(tenantId) is { } cached)
        {
            return cached;
        }

        var stored = await credentials.GetAsync(tenantId, GibPortalCredentialRepository.ChannelEFatura, ct)
            ?? throw new ForbiddenOperationException("EFATURA_PORTAL_NOT_CONNECTED", "Bu işlem için önce GİB e-Fatura Portal'a bağlanın.");

        var session = ToSession(stored);
        if (!string.IsNullOrEmpty(stored.Token))
        {
            sessions.Save(session, stored.Token);
            return (session, stored.Token);
        }

        return await ReloginFromStoredAsync(stored, ct);
    }

    private async Task<(EFaturaPortalSession Session, string Token)> ReloginFromStoredAsync(StoredPortalCredential stored, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            throw new ProviderUnavailableException("GİB e-Fatura Portal bağlantısı devre dışı (EFatura:Enabled=false).");
        }

        EFaturaLoginResult login;
        try
        {
            login = await client.LoginTestAsync(stored.UserCode, stored.Password, ct);
        }
        catch (GibPortalException ex)
        {
            sessions.Remove(stored.TenantId);
            throw new ForbiddenOperationException("EFATURA_PORTAL_SESSION_EXPIRED", "Kayıtlı GİB e-Fatura Portal hesabıyla otomatik yeniden bağlanılamadı: " + ex.Message);
        }

        await credentials.UpdateTokenAsync(stored.TenantId, GibPortalCredentialRepository.ChannelEFatura, login.Token, clock.UtcNow, ct);
        var session = ToSession(stored);
        sessions.Save(session, login.Token);
        return (session, login.Token);
    }

    private async Task<T> WithSessionAsync<T>(Func<EFaturaPortalSession, string, Task<T>> action, CancellationToken ct)
    {
        var (session, token) = await RequireSessionAsync(ct);
        try
        {
            return await action(session, token);
        }
        catch (GibPortalException)
        {
            // Token expired after IIS recycle or GİB idle timeout; retry once with saved DB credentials.
            sessions.Remove(session.TenantId);
            var stored = await credentials.GetAsync(session.TenantId, GibPortalCredentialRepository.ChannelEFatura, ct);
            if (stored is null)
            {
                throw;
            }

            var (refreshed, freshToken) = await ReloginFromStoredAsync(stored, ct);
            return await action(refreshed, freshToken);
        }
    }

    private static EFaturaPortalSession ToSession(StoredPortalCredential stored) => new(
        stored.TenantId,
        stored.ConnectedBy,
        stored.Environment,
        stored.UserCode,
        stored.PortalTaxId ?? string.Empty,
        stored.PortalTitle ?? stored.UserCode,
        stored.ConnectedAt,
        stored.ConnectedBy,
        stored.ConnectedByName);

    private static void ValidateRange(DateOnly from, DateOnly to)
    {
        if (to < from)
            throw new ValidationFailedException("DATE_RANGE", "Bitiş tarihi başlangıç tarihinden önce olamaz.", []);
        if (to.DayNumber - from.DayNumber > 366)
            throw new ValidationFailedException("DATE_RANGE", "GİB e-Fatura sorgusu en fazla 366 günlük (1 yıl) aralık için yapılabilir.", []);
    }

    internal static string MaskTaxId(string? raw)
    {
        var value = raw?.Trim() ?? string.Empty;
        if (TaxIdentifier.TryParse(value, out var parsed, out _))
            return parsed.Masked();
        return value.Length >= 5
            ? string.Concat(value.AsSpan(0, 3), new string('*', value.Length - 5), value.AsSpan(value.Length - 2))
            : "***";
    }

    private static string MaskCode(string code)
    {
        var trimmed = code.Trim();
        return trimmed.Length <= 4 ? "****" : string.Concat(trimmed.AsSpan(0, 2), new string('*', trimmed.Length - 4), trimmed.AsSpan(trimmed.Length - 2));
    }

    private Task AuditAsync(string action, string entityId, string result, object? data, string? failure, CancellationToken ct) =>
        audit.AppendActorAsync(context.RequireTenant(), new AuditEntry(action, "EFaturaPortal", entityId, result, data, failure), ct);
}
