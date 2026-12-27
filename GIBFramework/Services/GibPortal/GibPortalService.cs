using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Schema;
using GIBFramework.DAL;
using GIBFramework.DAL.GibPortal;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.GibPortal;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Evidence;
using GIBFramework.Services.Invoices;
using GIBFramework.Services.Ubl;

namespace GIBFramework.Services.GibPortal;

public sealed record GibPortalStatus(
    bool Connected,
    GibPortalEnvironment? Environment,
    string? PortalTaxId,
    string? PortalTitle,
    string? PortalUserCode,
    DateTimeOffset? ConnectedAt,
    bool ProductionAllowed,
    string? ConnectedBy = null,
    string? ConnectedByName = null);

public sealed record GibPortalDraftResult(Guid Ettn, string? PortalDocumentNumber, GibPortalEnvironment Environment);

public sealed record GibPortalSmsResult(string MaskedPhone, int ValidMinutes);

public sealed record GibPortalTestUser(string UserCode, string Password);

public sealed class GibPortalService(
    GibPortalClient client,
    GibPortalSessionStore sessions,
    GibPortalCredentialRepository credentials,
    GibPortalOptions options,
    InvoiceService invoices,
    ITenantRepository tenants,
    IXmlSigner signer,
    UblValidator validator,
    IEvidenceVault vault,
    IAuditTrail audit,
    ITenantContext context,
    IHttpContextAccessor httpContextAccessor,
    IClock clock,
    SqlConnectionFactory connections)
{
    public const string ProviderReference = "GIB-EARSIV-PORTAL";

    public GibPortalStatus Status()
    {
        var current = sessions.Get(context.RequireTenant());
        var s = current?.Session;
        return new GibPortalStatus(
            s is not null,
            s?.Environment,
            s?.PortalTaxId,
            s?.PortalTitle,
            s?.PortalUserCodeMasked,
            s?.ConnectedAt,
            options.AllowProduction,
            s?.ConnectedBy ?? s?.OwnerUserId,
            s?.ConnectedByName);
    }

    public async Task<GibPortalStatus> StatusAsync(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        var current = sessions.Get(tenantId);
        if (current is not null)
        {
            var s = current.Value.Session;
            return new GibPortalStatus(
                true, s.Environment, s.PortalTaxId, s.PortalTitle, s.PortalUserCodeMasked, s.ConnectedAt,
                options.AllowProduction, s.ConnectedBy ?? s.OwnerUserId, s.ConnectedByName);
        }

        var stored = await credentials.GetAsync(tenantId, GibPortalCredentialRepository.ChannelEArsiv, ct);
        if (stored is null)
        {
            return new GibPortalStatus(false, null, null, null, null, null, options.AllowProduction);
        }

        var hydrated = ToSession(stored);
        if (!string.IsNullOrEmpty(stored.Token))
        {
            sessions.Save(hydrated, stored.Token);
        }

        return new GibPortalStatus(
            true,
            hydrated.Environment,
            hydrated.PortalTaxId,
            hydrated.PortalTitle,
            hydrated.PortalUserCodeMasked,
            hydrated.ConnectedAt,
            options.AllowProduction,
            hydrated.ConnectedBy,
            hydrated.ConnectedByName);
    }

    public async Task<GibPortalTestUser> SuggestTestUserAsync(CancellationToken ct)
    {
        if (!options.Enabled)
        {
            throw new ProviderUnavailableException("GİB e-Arşiv Portal bağlantısı devre dışı (GibPortal:Enabled=false).");
        }

        try
        {
            return new GibPortalTestUser(await client.SuggestTestUserAsync(ct), GibPortalProtocol.TestUserPassword);
        }
        catch (GibPortalException ex)
        {
            throw new ProviderUnavailableException(ex.Message);
        }
    }

    public async Task<GibPortalStatus> ConnectAsync(GibPortalEnvironment environment, string userCode, string password, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            throw new ProviderUnavailableException("GİB e-Arşiv Portal bağlantısı devre dışı (GibPortal:Enabled=false).");
        }

        if (environment == GibPortalEnvironment.Production && !options.AllowProduction)
        {
            throw new ForbiddenOperationException("GIB_PORTAL_PRODUCTION_DISABLED", "Canlı GİB portal bağlantısı kapalı (GibPortal:AllowProduction=false). Yönetici açmadan yalnızca test portalı kullanılabilir.");
        }

        if (string.IsNullOrWhiteSpace(userCode) || string.IsNullOrEmpty(password))
        {
            throw new ValidationFailedException("GIB_PORTAL_CREDENTIALS", "GİB kullanıcı kodu ve şifre zorunludur.", []);
        }

        var tenantId = context.RequireTenant();
        var userId = context.RequireUser();
        var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");

        string token;
        try
        {
            token = await client.LoginAsync(environment, userCode.Trim(), password, ct);
        }
        catch (GibPortalException ex)
        {
            await AuditAsync("GIB_PORTAL_LOGIN_FAILED", tenantId.ToString(), "Failure", new { environment, user = Mask(userCode) }, ex.Message, ct);
            throw new ForbiddenOperationException("GIB_PORTAL_LOGIN_FAILED", ex.Message);
        }

        var info = await client.GetUserInfoAsync(environment, token, ct);
        if (environment == GibPortalEnvironment.Production && info.TaxId != tenant.Profile.TaxId)
        {
            await client.LogoutAsync(environment, token, ct);
            await AuditAsync("GIB_PORTAL_TAXID_MISMATCH", tenantId.ToString(), "Failure", new { environment, portal = info.TaxId }, null, ct);
            throw new ForbiddenOperationException("GIB_PORTAL_TAXID_MISMATCH",
                $"GİB portal hesabının VKN/TCKN'si ({info.TaxId}) bu firmanın VKN/TCKN'si ({tenant.Profile.TaxId}) ile aynı değil. Başka bir mükellef adına fatura düzenlenemez.");
        }

        var title = string.IsNullOrWhiteSpace(info.Title) ? $"{info.FirstName} {info.LastName}".Trim() : info.Title;
        var cleanUserCode = userCode.Trim();
        var now = clock.UtcNow;
        var actorName = httpContextAccessor.HttpContext?.User.Identity?.Name;

        // Aynı firma için önceki bir e-Arşiv bağlantısı varsa kapatılıp DB'den silinir ve yenisi kaydedilir (max 1 kayıt).
        if (sessions.Get(tenantId) is { } previous)
        {
            sessions.Remove(tenantId);
            await client.LogoutAsync(previous.Session.Environment, previous.Token, ct);
        }

        await credentials.ReplaceAsync(new StoredPortalCredentialSave(
            TenantId: tenantId,
            Channel: GibPortalCredentialRepository.ChannelEArsiv,
            Environment: environment,
            UserCode: cleanUserCode,
            Password: password,
            Token: token,
            PortalTaxId: info.TaxId,
            PortalTitle: title,
            ConnectedBy: userId,
            ConnectedByName: actorName,
            ConnectedAt: now), ct);

        sessions.Save(new GibPortalSession(tenantId, userId, environment, cleanUserCode, info.TaxId, title, now, userId, actorName), token);
        await AuditAsync("GIB_PORTAL_CONNECTED", tenantId.ToString(), "Success", new { environment, user = Mask(cleanUserCode), portalTaxId = info.TaxId, connectedBy = userId, connectedAt = now }, null, ct);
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
            await client.LogoutAsync(current.Session.Environment, current.Token, ct);
        }
        else if (await credentials.GetAsync(tenantId, GibPortalCredentialRepository.ChannelEArsiv, ct) is { } stored)
        {
            env = stored.Environment;
            if (!string.IsNullOrEmpty(stored.Token))
            {
                await client.LogoutAsync(stored.Environment, stored.Token, ct);
            }
        }

        await credentials.DeleteAsync(tenantId, GibPortalCredentialRepository.ChannelEArsiv, ct);
        if (env is not null)
        {
            await AuditAsync("GIB_PORTAL_DISCONNECTED", tenantId.ToString(), "Success", new { Environment = env }, null, ct);
        }
    }

    public async Task<GibPortalRecipient> LookupRecipientAsync(string taxId, CancellationToken ct) =>
        await WithSessionAsync((s, tok) => client.GetRecipientAsync(s.Environment, tok, taxId, ct), ct);

    public async Task<GibPortalDraftResult> CreateDraftAsync(Guid invoiceId, CancellationToken ct)
    {
        var (session, _) = await RequireSessionAsync(ct);
        await using var invoiceLock = await connections.AcquireTenantLockAsync(session.TenantId, $"invoice-sign:{invoiceId:N}", ct);

        var invoice = await invoices.GetAsync(invoiceId, ct);
        if (invoice.Status != DocumentStatus.Approved)
        {
            throw new DomainException("INVOICE_STATE", $"GİB portalında taslak için fatura onaylı (Approved) olmalıdır (mevcut: {invoice.Status}).");
        }

        await invoices.EnsureCurrentRouteAsync(invoice, ct);
        var unsupported = GibPortalDraftMapper.Unsupported(invoice);
        if (unsupported.Count > 0)
        {
            throw new ValidationFailedException("GIB_PORTAL_UNSUPPORTED", "Bu fatura GİB e-Arşiv Portal üzerinden düzenlenemez.", unsupported);
        }

        var draft = GibPortalDraftMapper.Map(invoice);
        await using var accountLock = await connections.AcquireTenantLockAsync(session.TenantId, $"portal-account:{session.Environment}:{session.PortalTaxId}", ct);
        var day = invoice.IssueDate;
        var stages = await vault.ListAsync(invoice.TenantId, invoice.Id, ct);
        var latest = stages.LastOrDefault(stage => stage.Stage is "gib-portal-draft-requested" or "gib-portal-draft-deleted");
        Guid? returnedEttn = null;
        PortalDraftAttempt attempt;
        if (latest is { Stage: "gib-portal-draft-requested" })
        {
            var data = await vault.ReadAsync(invoice.TenantId, invoice.Id, latest.Sequence, "attempt.json", ct)
                ?? throw new ConflictException("GIB_PORTAL_DRAFT_RECONCILIATION", "Önceki GİB taslak isteğinin kanıtı okunamadı.");
            attempt = JsonDefaults.Deserialize<PortalDraftAttempt>(Encoding.UTF8.GetString(data));
            if (attempt.Environment != session.Environment || attempt.TaxId != session.PortalTaxId)
            {
                throw new ConflictException("GIB_PORTAL_DRAFT_RECONCILIATION", "Önceki GİB taslak isteğini aynı portal hesabı ve ortamda doğrulayın.");
            }
            var receipt = stages.LastOrDefault(stage => stage.Sequence > latest.Sequence && stage.Stage == "gib-portal-draft-receipt");
            if (receipt is not null && await vault.ReadAsync(invoice.TenantId, invoice.Id, receipt.Sequence, "ettn.txt", ct) is { } proof
                && Guid.TryParse(Encoding.UTF8.GetString(proof), out var recorded))
            {
                returnedEttn = recorded;
            }
        }
        else
        {
            var before = (await WithSessionAsync((s, tok) => client.ListDraftsAsync(s.Environment, tok, day, day, ct), ct)).Select(r => r.Ettn).ToArray();
            attempt = new PortalDraftAttempt(session.Environment, session.PortalTaxId, before);
            await vault.StoreAsync(invoice.TenantId, invoice.Id, day.Year, "gib-portal-draft-requested",
                [new EvidenceItem("attempt.json", "application/json", JsonDefaults.SerializeToUtf8(attempt, indented: false))],
                RetentionClass.SpecialIntegratorLog, ct);
            returnedEttn = await WithSessionAsync((s, tok) => client.CreateDraftAsync(s.Environment, tok, draft, ct), ct);
            if (returnedEttn is { } received)
            {
                using var evidenceDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await vault.StoreAsync(invoice.TenantId, invoice.Id, day.Year, "gib-portal-draft-receipt",
                    [new EvidenceItem("ettn.txt", "text/plain", Encoding.UTF8.GetBytes(received.ToString("D")))],
                    RetentionClass.SpecialIntegratorLog, evidenceDeadline.Token);
            }
        }

        var known = attempt.Before.Select(value => Guid.TryParse(value, out var id) ? id : Guid.Empty).ToHashSet();
        GibPortalDocumentRow? created = null;
        for (var poll = 0; poll < 4 && created is null; poll++)
        {
            if (poll > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(750 * poll), ct);
            }

            var matches = (await WithSessionAsync((s, tok) => client.ListDraftsAsync(s.Environment, tok, day, day, ct), ct))
                .Where(r => Guid.TryParse(r.Ettn, out var actual) && actual != Guid.Empty && !known.Contains(actual) && r.IsDated(day)
                    && (returnedEttn is { } expected
                        ? expected == actual
                            && (r.RecipientTaxId is null || r.RecipientTaxId == invoice.Customer.TaxId)
                        : r.RecipientTaxId == invoice.Customer.TaxId))
                .Take(2).ToList();
            if (matches.Count > 1)
            {
                throw new ConflictException("GIB_PORTAL_DRAFT_RECONCILIATION", "GİB portalında birden fazla taslak eşleşti. Kayıtları kontrol edin.");
            }
            created = matches.FirstOrDefault();
        }

        if (created is null || !Guid.TryParse(created.Ettn, out var ettn))
        {
            throw new ConflictException("GIB_PORTAL_DRAFT_RECONCILIATION", "GİB henüz bu faturaya ait taslağı listelemedi. Aynı portal hesabıyla taslak durumunu tekrar kontrol edin.");
        }
        var draftItems = new List<EvidenceItem>
        {
            new("portal-draft-request.json", "application/json", JsonDefaults.SerializeToUtf8(draft, indented: true)),
            new("portal-draft-row.json", "application/json", Encoding.UTF8.GetBytes(created.Raw.GetRawText())),
        };
        try
        {
            var draftHtml = await WithSessionAsync((s, tok) => client.GetHtmlAsync(s.Environment, tok, created.Ettn, approved: false, ct), ct);
            if (!string.IsNullOrWhiteSpace(draftHtml))
            {
                draftItems.Add(new EvidenceItem("invoice.html", "text/html", Encoding.UTF8.GetBytes(draftHtml)));
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Best-effort draft HTML capture; live GetHtmlAsync remains available as fallback.
        }

        await vault.StoreAsync(invoice.TenantId, invoice.Id, invoice.IssueDate.Year, "gib-portal-draft",
            draftItems,
            RetentionClass.SpecialIntegratorLog, ct);
        await invoices.BeginExternalIssuanceAsync(invoice.Id, IssuanceChannel.GibPortal, session.Environment, ettn, created.DocumentNumber,
            $"GİB e-Arşiv Portal ({session.Environment}) taslağı: {created.Ettn}", new { session.Environment, created.Ettn, created.DocumentNumber }, ct);
        return new GibPortalDraftResult(ettn, created.DocumentNumber, session.Environment);
    }

    public async Task<GibPortalSmsResult> SendSmsAsync(Guid invoiceId, CancellationToken ct)
    {
        var (session, _) = await RequireSessionAsync(ct);
        await using var invoiceLock = await connections.AcquireTenantLockAsync(session.TenantId, $"invoice-sign:{invoiceId:N}", ct);
        var invoice = await RequirePortalInvoiceAsync(invoiceId, session, ct);
        if (session.Environment == GibPortalEnvironment.Test)
        {
            throw new DomainException("GIB_PORTAL_TEST_NO_SMS", "Test portalı SMS göndermez; imza için kod girmeden 'İmzala' kullanın.");
        }
        if (invoice.PortalSignatureRequested || invoice.PortalApprovalPending)
        {
            throw new ConflictException("GIB_PORTAL_RECONCILIATION", "Önceki imza işlemi için GİB durumunu doğrulayın.");
        }

        var phone = await WithSessionAsync((s, tok) => client.GetPhoneAsync(s.Environment, tok, ct), ct);
        var oid = await WithSessionAsync((s, tok) => client.SendSmsAsync(s.Environment, tok, phone, ct), ct);
        sessions.SavePendingSms(session, invoice.Id, invoice.Uuid, oid);
        await AuditAsync("GIB_PORTAL_SMS_SENT", invoice.Id.ToString(), "Success", new { phone = MaskPhone(phone) }, null, ct);
        return new GibPortalSmsResult(MaskPhone(phone), 5);
    }

    public async Task<Invoice> SignAsync(Guid invoiceId, string? smsCode, CancellationToken ct)
    {
        var (session, _) = await RequireSessionAsync(ct);
        await using var invoiceLock = await connections.AcquireTenantLockAsync(session.TenantId, $"invoice-sign:{invoiceId:N}", ct);
        var invoice = await RequirePortalInvoiceAsync(invoiceId, session, ct);
        var ettn = invoice.Uuid.ToString("D");
        var row = await FindRowAsync(invoice, ettn, ct)
            ?? throw new NotFoundException("Taslak GİB portalında bulunamadı (silinmiş olabilir).");

        if (!row.IsApproved)
        {
            await invoices.EnsureCurrentRouteAsync(invoice, ct);
            if (invoice.PortalSignatureRequested || invoice.PortalApprovalPending)
            {
                throw new ConflictException("GIB_PORTAL_RECONCILIATION", "Önceki imzanın sonucu GİB portalında henüz doğrulanamadı.");
            }
            if (session.Environment == GibPortalEnvironment.Production)
            {
                if (smsCode is not { Length: 6 } || !smsCode.All(char.IsAsciiDigit))
                {
                    throw new ValidationFailedException("GIB_PORTAL_SMS_CODE", "6 haneli SMS onay kodu gereklidir.", []);
                }

                var oid = sessions.GetPendingSms(session, invoice.Id, invoice.Uuid)
                    ?? throw new DomainException("GIB_PORTAL_SMS_EXPIRED", "SMS kodu isteği bulunamadı veya süresi doldu; yeniden kod isteyin.");
                await invoices.SetPortalSignatureRequestedAsync(invoice.Id, requested: true, ct);
                if (!await WithSessionAsync((s, tok) => client.VerifySmsAndSignAsync(s.Environment, tok, smsCode, oid, [row], ct), ct))
                {
                    using var rejectionDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    await invoices.SetPortalSignatureRequestedAsync(invoice.Id, requested: false, rejectionDeadline.Token);
                    throw new ValidationFailedException("GIB_PORTAL_SMS_INVALID", "SMS onay kodu GİB tarafından kabul edilmedi.", []);
                }

                sessions.RemovePendingSms(session, invoice.Id, invoice.Uuid);
            }
            else
            {
                await invoices.SetPortalSignatureRequestedAsync(invoice.Id, requested: true, ct);
                try
                {
                    await WithSessionAsync(async (s, tok) => { await client.SignWithHsmAsync(s.Environment, tok, [row], ct); return true; }, ct);
                }
                catch (ValidationFailedException ex)
                {
                    using var rejectionDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    await invoices.SetPortalSignatureRequestedAsync(invoice.Id, requested: false, rejectionDeadline.Token);
                    if (ex.Message.Contains("yetkiniz yok", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ForbiddenOperationException(
                            "GIB_PORTAL_TEST_SIGN_RESTRICTED",
                            "GİB e-Arşiv Test Portalı test kullanıcılarına (333333xx) HSM/SMS ile imzalama yetkisi vermiyor (GİB yanıtı: 'Bu işlem için yetkiniz yok'). Faturanız GİB Portal'da imzasız taslak olarak oluşturuldu ve resmî GİB ETTN/belge no alındı; imzalama işlemi canlı GİB Portal hesabında SMS onay kodu ile tamamlanır.");
                    }

                    throw;
                }
            }

            row = null;
            for (var poll = 0; poll < 4; poll++)
            {
                if (poll > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(600 * poll), ct);
                }

                row = await FindRowAsync(invoice, ettn, ct);
                if (row is { IsApproved: true })
                {
                    break;
                }
            }

            if (row is not { IsApproved: true })
            {
                throw new GibPortalException("İmza isteği gönderildi ancak belge GİB portalında henüz 'Onaylandı' görünmüyor; birkaç saniye sonra tekrar deneyin.");
            }
        }

        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
        {
            await invoices.MarkPortalApprovalAsync(invoice.Id, row.DocumentNumber, deadline.Token);
        }

        var zip = await WithSessionAsync((s, tok) => client.DownloadZipAsync(s.Environment, tok, ettn, ct), ct);
        var items = new List<EvidenceItem>
        {
            new("gib-portal.zip", "application/zip", zip),
            new("portal-signed-row.json", "application/json", Encoding.UTF8.GetBytes(row.Raw.GetRawText())),
        };

        string? signedSha = null;
        SignatureVerification? signature = null;
        var ublIssues = new List<UblIssue>();
        byte[]? xml = null, html = null;
        try
        {
            (xml, html) = ExtractZip(zip);
            if (xml is not null)
            {
                using var xmlStream = new MemoryStream(xml);
                var doc = UblInvoiceReader.LoadSecure(xmlStream);
                signature = signer.Verify(doc, requireTrustedCertificate: session.Environment == GibPortalEnvironment.Production);
                ublIssues.AddRange(validator.Validate(doc, requireSignature: true));
                var summary = UblInvoiceReader.Read(doc);
                if (!Guid.TryParse(summary.Uuid, out var signedEttn) || signedEttn != invoice.Uuid
                    || string.IsNullOrWhiteSpace(row.DocumentNumber) || summary.Id != row.DocumentNumber
                    || summary.Supplier.TaxId != invoice.Supplier.TaxId || summary.Customer.TaxId != invoice.Customer.TaxId
                    || summary.Currency != invoice.Currency || summary.PayableAmount != invoice.Totals.PayableAmount)
                {
                    ublIssues.Add(new UblIssue("GIB_PORTAL_IDENTITY", FindingSeverity.Error, "İmzalı belgenin kimliği veya tutarı beklenen faturayla uyuşmuyor."));
                }
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or XmlSchemaException or DomainException)
        {
            ublIssues.Add(new UblIssue("GIB_PORTAL_EVIDENCE", FindingSeverity.Error, "Portal arşivi veya imzalı XML doğrulanamadı."));
        }

        var valid = xml is not null && signature?.IsValid == true && ublIssues.All(i => i.Severity != FindingSeverity.Error);
        var canComplete = !string.IsNullOrWhiteSpace(row.DocumentNumber)
            && (session.Environment != GibPortalEnvironment.Production || valid);
        if (xml is not null)
        {
            signedSha = Hashing.Sha256Hex(xml);
            items.Add(new EvidenceItem(canComplete ? "signed.xml" : "unverified.xml", "application/xml", xml));
        }
        if (html is null && canComplete)
        {
            try
            {
                var portalHtml = await WithSessionAsync((s, tok) => client.GetHtmlAsync(s.Environment, tok, ettn, approved: true, ct), ct);
                if (!string.IsNullOrWhiteSpace(portalHtml))
                {
                    html = Encoding.UTF8.GetBytes(portalHtml);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {

            }
        }
        if (html is not null && canComplete)
        {
            items.Add(new EvidenceItem("invoice.html", "text/html", html));
        }

        items.Add(new EvidenceItem("verification.json", "application/json", JsonDefaults.SerializeToUtf8(new { signature, ublIssues, environment = session.Environment }, indented: true)));
        var manifest = await vault.StoreAsync(invoice.TenantId, invoice.Id, invoice.IssueDate.Year, canComplete ? "signed" : "portal-reconciliation", items, RetentionClass.VukDocument, ct);
        if (!canComplete)
        {
            throw new DomainException("GIB_PORTAL_EVIDENCE_INVALID", "GİB onayı alındı. İmzalı belge doğrulanamadı; mutabakat gerekiyor.");
        }

        return await invoices.CompleteExternalIssuanceAsync(
            invoice.Id,
            row.DocumentNumber ?? throw new GibPortalException("GİB portalı belge numarası döndürmedi."),
            signedSha,
            signature?.SignerSubject,
            $"{ProviderReference}:{session.Environment}",
            valid && session.Environment == GibPortalEnvironment.Production,
            new { session.Environment, row.DocumentNumber, ettn, manifest.ManifestHash, signatureValid = signature?.IsValid, ublErrors = ublIssues.Count(i => i.Severity == FindingSeverity.Error) },
            ct);
    }

    public async Task<IReadOnlyList<GibPortalDocumentRow>> ListDocumentsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        ValidateRange(from, to);
        return await WithSessionAsync((session, token) => ListChunkedAsync(
            from,
            to,
            maxChunkSpanDays: 6,
            sequential: session.Environment == GibPortalEnvironment.Production,
            (start, end, tokenCt) => client.ListDraftsAsync(session.Environment, token, start, end, tokenCt),
            row => row.Ettn,
            ct), ct);
    }

    public async Task<IReadOnlyList<System.Text.Json.JsonElement>> ListIssuedToMeAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        ValidateRange(from, to);
        return await WithSessionAsync((session, token) => ListChunkedAsync(
            from,
            to,
            maxChunkSpanDays: 6,
            sequential: session.Environment == GibPortalEnvironment.Production,
            (start, end, tokenCt) => client.ListIssuedToMeAsync(session.Environment, token, start, end, tokenCt),
            row =>
            {
                if (row.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    foreach (var k in new[] { "ettn", "faturaUuid", "belgeNumarasi", "faturaNo" })
                    {
                        if (row.TryGetProperty(k, out var prop) && prop.ValueKind == System.Text.Json.JsonValueKind.String
                            && prop.GetString() is { Length: > 0 } val)
                        {
                            return val;
                        }
                    }
                }
                return row.GetRawText();
            },
            ct), ct);
    }

    private static async Task<IReadOnlyList<T>> ListChunkedAsync<T>(
        DateOnly from,
        DateOnly to,
        int maxChunkSpanDays,
        bool sequential,
        Func<DateOnly, DateOnly, CancellationToken, Task<IReadOnlyList<T>>> fetch,
        Func<T, string?> keySelector,
        CancellationToken ct)
    {
        if (to.DayNumber - from.DayNumber <= maxChunkSpanDays)
        {
            return await fetch(from, to, ct);
        }

        var ranges = new List<(DateOnly Start, DateOnly End)>();
        for (var cursor = from; cursor <= to; cursor = cursor.AddDays(maxChunkSpanDays + 1))
        {
            var chunkEnd = cursor.AddDays(maxChunkSpanDays);
            if (chunkEnd > to) chunkEnd = to;
            ranges.Add((cursor, chunkEnd));
        }

        IReadOnlyList<T>[] batches;
        if (sequential)
        {
            batches = new IReadOnlyList<T>[ranges.Count];
            for (var i = 0; i < ranges.Count; i++)
            {
                batches[i] = await fetch(ranges[i].Start, ranges[i].End, ct);
            }
        }
        else
        {
            batches = await Task.WhenAll(ranges.Select(r => fetch(r.Start, r.End, ct)));
        }
        var merged = new List<T>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var batch in batches)
        {
            foreach (var item in batch)
            {
                var key = keySelector(item);
                if (string.IsNullOrWhiteSpace(key) || seen.Add(key))
                {
                    merged.Add(item);
                }
            }
        }

        return merged;
    }

    public async Task<string> GetDocumentHtmlAsync(string ettn, bool approved, CancellationToken ct)
    {
        if (!Guid.TryParse(ettn, out _))
        {
            throw new ValidationFailedException("GIB_PORTAL_ETTN", "ETTN geçersiz.", []);
        }

        return await WithSessionAsync((session, token) => client.GetHtmlAsync(session.Environment, token, ettn, approved, ct), ct);
    }

    public async Task<(byte[] Bytes, string ContentType, string Extension)> DownloadDocumentAsync(string ettn, string kind, bool approved, CancellationToken ct)
    {
        if (!Guid.TryParse(ettn, out _))
        {
            throw new ValidationFailedException("GIB_PORTAL_ETTN", "ETTN geçersiz.", []);
        }

        var normalized = (kind ?? "zip").Trim().ToLowerInvariant();
        if (normalized == "html")
        {
            var html = await GetDocumentHtmlAsync(ettn, approved, ct);
            return (Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", "html");
        }

        var zip = await WithSessionAsync((session, token) => client.DownloadZipAsync(session.Environment, token, ettn, ct), ct);
        if (normalized == "xml")
        {
            var (xml, _) = ExtractZip(zip);
            if (xml is not { Length: > 0 })
            {
                throw new NotFoundException("GİB belge arşivi içinde XML bulunamadı.");
            }

            return (xml, "application/xml", "xml");
        }

        return (zip, "application/zip", "zip");
    }

    public async Task<GibPortalUserInfo> GetUserInfoAsync(CancellationToken ct) =>
        await WithSessionAsync((session, token) => client.GetUserInfoAsync(session.Environment, token, ct), ct);

    private static void ValidateRange(DateOnly from, DateOnly to)
    {
        if (to < from || to.DayNumber - from.DayNumber > 31)
        {
            throw new ValidationFailedException("GIB_PORTAL_RANGE", "Tarih aralığı en fazla 31 gün olabilir ve bitiş başlangıçtan önce olamaz.", []);
        }
    }

    public async Task<string> GetHtmlAsync(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await invoices.GetAsync(invoiceId, ct);
        if (invoice.IssuanceChannel != IssuanceChannel.GibPortal)
        {
            throw new DomainException("INVOICE_CHANNEL", "Bu fatura GİB portal kanalında değil.");
        }

        var signedManifest = (await vault.ListAsync(invoice.TenantId, invoice.Id, ct)).LastOrDefault(m => m.Stage == "signed");
        if (signedManifest is not null && await vault.ReadAsync(invoice.TenantId, invoice.Id, signedManifest.Sequence, "invoice.html", ct) is { } stored)
        {
            return Messaging.InvoiceDocumentService.DecodeProviderHtml(stored);
        }

        var isApprovedOnPortal = invoice.Status is DocumentStatus.Sent or DocumentStatus.Acknowledged
            or DocumentStatus.Delivered or DocumentStatus.Accepted or DocumentStatus.Cancelled or DocumentStatus.Objected;
        return await WithSessionAsync((s, tok) => client.GetHtmlAsync(s.Environment, tok, invoice.Uuid.ToString("D"),
            approved: isApprovedOnPortal, ct), ct);
    }

    public async Task<Invoice> DeleteDraftAsync(Guid invoiceId, string reason, CancellationToken ct)
    {
        var (session, _) = await RequireSessionAsync(ct);
        await using var invoiceLock = await connections.AcquireTenantLockAsync(session.TenantId, $"invoice-sign:{invoiceId:N}", ct);
        var invoice = await RequirePortalInvoiceAsync(invoiceId, session, ct);
        var row = await FindRowAsync(invoice, invoice.Uuid.ToString("D"), ct);
        if (row is { IsApproved: true })
        {
            throw new DomainException("GIB_PORTAL_ALREADY_SIGNED", "Belge GİB'de imzalanmış; silinemez. 'İmzala' ile süreci tamamlayın veya iptal talebi açın.");
        }

        if (row is not null)
        {
            await WithSessionAsync(async (s, tok) => { await client.DeleteDraftsAsync(s.Environment, tok, [row], reason, ct); return true; }, ct);
        }

        await vault.StoreAsync(invoice.TenantId, invoice.Id, invoice.IssueDate.Year, "gib-portal-draft-deleted",
            [new EvidenceItem("deletion.json", "application/json", JsonDefaults.SerializeToUtf8(new { invoice.Uuid, reason }, indented: false))],
            RetentionClass.SpecialIntegratorLog, ct);
        return await invoices.AbortExternalIssuanceAsync(invoice.Id, "GİB portal taslağı silindi: " + reason, ct);
    }

    public async Task<string> RequestCancellationAsync(Guid invoiceId, string reason, CancellationToken ct)
    {
        _ = await RequireSessionAsync(ct);
        var invoice = await invoices.GetAsync(invoiceId, ct);
        if (invoice.IssuanceChannel != IssuanceChannel.GibPortal || invoice.Status != DocumentStatus.Sent)
        {
            throw new DomainException("INVOICE_STATE", "İptal talebi yalnızca GİB portalında düzenlenmiş (Sent) faturalar için açılabilir.");
        }

        var issuedOn = DateOnly.FromDateTime(TurkeyTime.ToTurkey(invoice.SignedAt ?? invoice.UpdatedAt).DateTime);
        if (clock.TurkeyToday.DayNumber - issuedOn.DayNumber > CancellationWindowDays)
        {
            throw new ValidationFailedException("GIB_PORTAL_CANCEL_WINDOW",
                $"İptal bildirimi teslimden itibaren {CancellationWindowDays} gün içinde yapılabilir; süre geçmiş görünüyor.", []);
        }

        var message = await WithSessionAsync((s, tok) => client.CreateCancellationRequestAsync(s.Environment, tok, invoice.Uuid.ToString("D"), reason, ct), ct);
        await invoices.RecordActionAsync(
            new InvoiceAction { Id = Guid.CreateVersion7(), InvoiceId = invoice.Id, Kind = InvoiceActionKind.Cancellation, Reason = reason, Status = "Requested", ProviderReference = ProviderReference, Method = "GIB_PORTAL" },
            "INVOICE_CANCELLATION_REQUESTED",
            new { message },
            ct);
        return message;
    }

    public const int CancellationWindowDays = 8;

    private async Task<(GibPortalSession Session, string Token)> RequireSessionAsync(CancellationToken ct)
    {
        var tenantId = context.RequireTenant();
        if (sessions.Get(tenantId) is { } cached)
        {
            return cached;
        }

        var stored = await credentials.GetAsync(tenantId, GibPortalCredentialRepository.ChannelEArsiv, ct)
            ?? throw new ForbiddenOperationException("GIB_PORTAL_NOT_CONNECTED", "GİB e-Arşiv Portal oturumu yok veya süresi doldu. GİB kullanıcı kodu ve şifrenizle yeniden bağlanın.");

        var session = ToSession(stored);
        if (!string.IsNullOrEmpty(stored.Token))
        {
            sessions.Save(session, stored.Token);
            return (session, stored.Token);
        }

        return await ReloginFromStoredAsync(stored, ct);
    }

    private async Task<(GibPortalSession Session, string Token)> ReloginFromStoredAsync(StoredPortalCredential stored, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            throw new ProviderUnavailableException("GİB e-Arşiv Portal bağlantısı devre dışı (GibPortal:Enabled=false).");
        }

        if (stored.Environment == GibPortalEnvironment.Production && !options.AllowProduction)
        {
            throw new ForbiddenOperationException("GIB_PORTAL_PRODUCTION_DISABLED", "Canlı GİB portal bağlantısı kapalı.");
        }

        string freshToken;
        try
        {
            freshToken = await client.LoginAsync(stored.Environment, stored.UserCode, stored.Password, ct);
        }
        catch (GibPortalException ex)
        {
            sessions.Remove(stored.TenantId);
            throw new ForbiddenOperationException("GIB_PORTAL_SESSION_EXPIRED", "Kayıtlı GİB e-Arşiv Portal hesabıyla otomatik yeniden bağlanılamadı: " + ex.Message);
        }

        await credentials.UpdateTokenAsync(stored.TenantId, GibPortalCredentialRepository.ChannelEArsiv, freshToken, clock.UtcNow, ct);
        var session = ToSession(stored);
        sessions.Save(session, freshToken);
        return (session, freshToken);
    }

    private async Task<T> WithSessionAsync<T>(Func<GibPortalSession, string, Task<T>> action, CancellationToken ct)
    {
        var (session, token) = await RequireSessionAsync(ct);
        try
        {
            return await action(session, token);
        }
        catch (GibPortalException ex) when (ex.SessionExpired)
        {
            sessions.Remove(session.TenantId);
            var stored = await credentials.GetAsync(session.TenantId, GibPortalCredentialRepository.ChannelEArsiv, ct);
            if (stored is not null)
            {
                var (refreshed, freshToken) = await ReloginFromStoredAsync(stored, ct);
                return await Call(refreshed, () => action(refreshed, freshToken));
            }

            throw new ForbiddenOperationException("GIB_PORTAL_SESSION_EXPIRED", "GİB portal oturumu zaman aşımına uğradı; yeniden bağlanın.");
        }
        catch (GibPortalException ex)
        {
            throw new ValidationFailedException("GIB_PORTAL_ERROR", ex.Message, []);
        }
        catch (HttpRequestException ex)
        {
            throw new ProviderUnavailableException("GİB portalına ulaşılamadı: " + ex.Message);
        }
        catch (TaskCanceledException ex) when (!ex.CancellationToken.IsCancellationRequested)
        {
            throw new ProviderUnavailableException("GİB portalı zamanında yanıt vermedi.");
        }
    }

    private static GibPortalSession ToSession(StoredPortalCredential stored) => new(
        stored.TenantId,
        stored.ConnectedBy,
        stored.Environment,
        stored.UserCode,
        stored.PortalTaxId ?? string.Empty,
        stored.PortalTitle ?? stored.UserCode,
        stored.ConnectedAt,
        stored.ConnectedBy,
        stored.ConnectedByName);

    private async Task<Invoice> RequirePortalInvoiceAsync(Guid invoiceId, GibPortalSession session, CancellationToken ct)
    {
        var invoice = await invoices.GetAsync(invoiceId, ct);
        if (invoice.DocumentType != EDocumentType.EArsiv)
        {
            throw new DomainException(
                "EFATURA_PORTAL_SIGN_EXTERNAL",
                "Bu belge bir e-Fatura taslağıdır. e-Fatura onaylama ve gönderme işlemi Mali Mühür / e-İmza ile GİB e-Fatura Portal üzerinden tamamlanır.");
        }

        if (invoice.IssuanceChannel != IssuanceChannel.GibPortal || invoice.Status != DocumentStatus.Signing)
        {
            throw new DomainException("INVOICE_STATE", "Bu işlem için faturanın GİB portalında imza bekleyen bir taslağı olmalıdır.");
        }

        if (invoice.PortalEnvironment != session.Environment)
        {
            throw new DomainException("GIB_PORTAL_ENVIRONMENT", $"Taslak {invoice.PortalEnvironment} ortamında; şu anki oturum {session.Environment}.");
        }

        return invoice;
    }

    private async Task<GibPortalDocumentRow?> FindRowAsync(Invoice invoice, string ettn, CancellationToken ct)
    {
        var rows = await WithSessionAsync((s, tok) => client.ListDraftsAsync(s.Environment, tok, invoice.IssueDate, invoice.IssueDate, ct), ct);
        return rows.FirstOrDefault(r => string.Equals(r.Ettn, ettn, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<T> Call<T>(GibPortalSession session, Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (GibPortalException ex) when (ex.SessionExpired)
        {
            sessions.Remove(session.TenantId, session.OwnerUserId);
            throw new ForbiddenOperationException("GIB_PORTAL_SESSION_EXPIRED", "GİB portal oturumu zaman aşımına uğradı; yeniden bağlanın.");
        }
        catch (GibPortalException ex)
        {
            throw new ValidationFailedException("GIB_PORTAL_ERROR", ex.Message, []);
        }
        catch (HttpRequestException ex)
        {
            throw new ProviderUnavailableException("GİB portalına ulaşılamadı: " + ex.Message);
        }
        catch (TaskCanceledException ex) when (!ex.CancellationToken.IsCancellationRequested)
        {
            throw new ProviderUnavailableException("GİB portalı zamanında yanıt vermedi.");
        }
    }

    private static (byte[]? Xml, byte[]? Html) ExtractZip(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        byte[]? Read(string extension)
        {
            const int maxBytes = 20 * 1024 * 1024;
            var entry = archive.Entries.FirstOrDefault(e => e.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                return null;
            }

            using var stream = entry.Open();
            using var buffer = new MemoryStream();
            if (entry.Length > maxBytes) throw new InvalidDataException("Portal arşiv kaydı boyut sınırını aştı.");
            var chunk = new byte[81920];
            int count;
            while ((count = stream.Read(chunk)) > 0)
            {
                if (buffer.Length + count > maxBytes) throw new InvalidDataException("Portal arşiv kaydı boyut sınırını aştı.");
                buffer.Write(chunk, 0, count);
            }
            return buffer.ToArray();
        }

        return (Read(".xml"), Read(".html"));
    }

    private Task AuditAsync(string action, string entityId, string result, object? data, string? failure, CancellationToken ct) =>
        audit.AppendAsync(new AuditEntry(action, "GibPortal", entityId, result, data, failure), null, ct);

    private static string Mask(string userCode)
    {
        var c = userCode.Trim();
        return c.Length <= 4 ? new string('*', c.Length) : string.Concat(c.AsSpan(0, 2), new string('*', c.Length - 4), c.AsSpan(c.Length - 2));
    }

    private static string MaskPhone(string phone)
    {
        var digits = new string(phone.Where(char.IsAsciiDigit).ToArray());
        return digits.Length < 4 ? "****" : new string('*', digits.Length - 4) + digits[^4..];
    }

    private sealed record PortalDraftAttempt(GibPortalEnvironment Environment, string TaxId, string[] Before);
}
