using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using System.Xml.Schema;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Evidence;
using GIBFramework.Services.Qr;
using GIBFramework.Services.Signing;
using GIBFramework.Services.Ubl;

namespace GIBFramework.Services.Invoices;

public sealed record ClientSignPreparation(
    Guid InvoiceId,
    string DocumentNumber,
    Guid Ettn,
    string SignatureId,
    string SignedInfoBase64,
    string SignedInfoSha256,
    string UnsignedXmlSha256);

public sealed partial class InvoiceService
{
    private const string ClientSignPreparedStage = "client-sign-prepared";

    /// <summary>
    /// Aktif Web E-İmza / Mali Mühür (WindowsStore, PFX oturumu veya geliştirme sertifikası) ile
    /// XAdES-BES imzalama yapar; XSD ve Schematron doğrulamasından geçirip kanıt kasasına yazar.
    /// </summary>
    public async Task<Invoice> SignWithWebCertificateAsync(Guid id, CancellationToken ct)
    {
        if (!providers.IntegratorAvailable)
        {
            throw new ProviderUnavailableException(
                "Fatura GİB'e iletilmeden yerel olarak imzalanamaz ve ETTN / belge numarası atanamaz. Lütfen GİB e-Arşiv / e-Fatura Portal üzerinden gönderip imzalayın veya GİB Doğrudan Entegrasyonu etkinleştirin.");
        }

        var (tenantId, actor) = Who();
        await using var signingLock = await connections.AcquireTenantLockAsync(tenantId, $"invoice-sign:{id:N}", ct);
        Invoice invoice;

        await using (var conn = await connections.OpenForTenantAsync(tenantId, ct))
        {
            await using var scope = await connections.BeginAsync(conn, ct);
            invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
            if (invoice.Status == DocumentStatus.Signing && invoice.IssuanceChannel == IssuanceChannel.Integrator)
            {
                await TransitionAsync(scope, invoice, DocumentStatus.Approved, actor, "Kesilen E-İmza işlemi yeniden başlatıldı.", ct);
            }

            Require(invoice, DocumentStatus.Approved);
            providers.RequireIntegrator(invoice.DocumentType);
            await EnsureCurrentRouteAsync(invoice, ct);
            signer.EnsureCertificateBelongsTo(invoice.Supplier.TaxId);
            await EnsureEArchiveReadyAsync(invoice, conn, scope.Transaction, ct);

            await AllocateDocumentNumberForSigningAsync(scope, conn, tenantId, invoice, actor, ct);
            await scope.Transaction.CommitAsync(ct);
        }

        try
        {
            var ubl = ublWriter.Write(invoice);
            var unsigned = ToBytes(ubl);
            var qrPayload = qr.BuildPayload(invoice);
            signer.Sign(ubl, UblInvoiceWriter.SignatureId(invoice.Uuid));
            var signedBytes = ToBytes(ubl);

            using var signedStream = new MemoryStream(signedBytes);
            var reloaded = UblInvoiceReader.LoadSecure(signedStream);
            var verification = signer.Verify(reloaded);
            ValidateSignedUblOrThrow(reloaded, verification);

            return await FinalizeSignedInvoiceAsync(
                tenantId, id, invoice, actor, unsigned, signedBytes, qrPayload, verification, "WebESign", ct);
        }
        catch (Exception ex)
        {
            await RollbackFailedSigningAsync(tenantId, id, actor, ex.Message);
            throw;
        }
    }

    /// <summary>
    /// Tarayıcı → Yerel PC USB Köprüsü (E-İmza / Mali Mühür) ile istemci tarafında imzalama için
    /// belge numarasını ayırır, XAdES-BES şablonunu üretir ve yalnızca kanonikleştirilmiş ds:SignedInfo
    /// baytlarını istemciye döner. Özel anahtar sunucuya hiç iletilmez.
    /// </summary>
    public async Task<ClientSignPreparation> PrepareClientSignAsync(
        Guid id,
        byte[] publicCertificateDer,
        bool skipTaxIdCheck,
        CancellationToken ct)
    {
        if (!providers.IntegratorAvailable)
        {
            throw new ProviderUnavailableException(
                "Fatura GİB'e iletilmeden yerel olarak imzalanamaz ve ETTN / belge numarası atanamaz. Lütfen GİB e-Arşiv / e-Fatura Portal üzerinden gönderip imzalayın veya GİB Doğrudan Entegrasyonu etkinleştirin.");
        }

        ArgumentNullException.ThrowIfNull(publicCertificateDer);
        if (publicCertificateDer.Length is 0 or > 64 * 1024)
        {
            throw new ValidationFailedException("ESIGN_CERT_INVALID", "Geçerli bir genel X.509 sertifikası gereklidir.", []);
        }

        X509Certificate2 publicCert;
        try
        {
            publicCert = X509CertificateLoader.LoadCertificate(publicCertificateDer);
        }
        catch (CryptographicException ex)
        {
            throw new ValidationFailedException("ESIGN_CERT_INVALID", "Genel sertifika okunamadı: " + ex.Message, []);
        }

        using (publicCert)
        {
            var signerTaxId = XadesSigner.OwnerTaxId(publicCert);
            var (tenantId, actor) = Who();
            await using var signingLock = await connections.AcquireTenantLockAsync(tenantId, $"invoice-sign:{id:N}", ct);
            Invoice invoice;

            await using (var conn = await connections.OpenForTenantAsync(tenantId, ct))
            {
                await using var scope = await connections.BeginAsync(conn, ct);
                invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
                if (invoice.Status == DocumentStatus.Signing && invoice.IssuanceChannel == IssuanceChannel.Integrator)
                {
                    await TransitionAsync(scope, invoice, DocumentStatus.Approved, actor, "Yarım kalan istemci E-İmza hazırlığı yenilendi.", ct);
                }

                Require(invoice, DocumentStatus.Approved);
                providers.RequireIntegrator(invoice.DocumentType);
                await EnsureCurrentRouteAsync(invoice, ct);

                if (!skipTaxIdCheck && !string.Equals(signerTaxId, invoice.Supplier.TaxId, StringComparison.Ordinal))
                {
                    throw new ForbiddenOperationException(
                        "SIGN_CERT_TAXID_MISMATCH",
                        string.IsNullOrWhiteSpace(signerTaxId)
                            ? "Seçili E-İmza / Mali Mühür sertifikasında VKN/TCKN bulunmuyor; belge imzalanmadı."
                            : $"Seçili E-İmza / Mali Mühür sertifikası ({signerTaxId}) bu firmaya ({invoice.Supplier.TaxId}) ait değil.");
                }

                if (providers.IntegratorAvailable)
                {
                    await EnsureEArchiveReadyAsync(invoice, conn, scope.Transaction, ct);
                }

                await AllocateDocumentNumberForSigningAsync(scope, conn, tenantId, invoice, actor, ct);
                await scope.Transaction.CommitAsync(ct);
            }

            try
            {
                var ubl = ublWriter.Write(invoice);
                var unsigned = ToBytes(ubl);
                var unsignedHash = Hashing.Sha256Hex(unsigned);
                var signatureId = UblInvoiceWriter.SignatureId(invoice.Uuid);
                var (preparedDoc, signedInfoBytes, signedInfoHash) = XadesSigner.PrepareExternalSignature(
                    ubl, signatureId, publicCert, clock.TurkeyNow);
                var preparedBytes = ToBytes(preparedDoc);

                await vault.StoreAsync(
                    tenantId,
                    invoice.Id,
                    invoice.IssueDate.Year,
                    ClientSignPreparedStage,
                    [
                        new EvidenceItem("unsigned.xml", "application/xml", unsigned),
                        new EvidenceItem("prepared.xml", "application/xml", preparedBytes),
                    ],
                    RetentionClass.VukDocument,
                    ct);

                return new ClientSignPreparation(
                    invoice.Id,
                    invoice.DocumentNumber!,
                    invoice.Uuid,
                    signatureId,
                    Convert.ToBase64String(signedInfoBytes),
                    Convert.ToHexStringLower(signedInfoHash),
                    unsignedHash);
            }
            catch (Exception ex)
            {
                await RollbackFailedSigningAsync(tenantId, id, actor, ex.Message);
                throw;
            }
        }
    }

    /// <summary>
    /// Kullanıcının yerel USB Mali Mühür / E-İmza tokenı ile ürettiği RSA-SHA256 imza değerini
    /// (veya imzalı UBL-TR XML belgesini) hazırlanan belgeye yerleştirir, doğrular (XAdES-BES + XSD + Schematron)
    /// ve faturayı tamamlar.
    /// </summary>
    public async Task<Invoice> CompleteClientSignAsync(
        Guid id,
        byte[]? signatureValueBytes,
        byte[]? signedXmlBytes,
        bool allowDevCertificate,
        CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        await using var signingLock = await connections.AcquireTenantLockAsync(tenantId, $"invoice-sign:{id:N}", ct);

        Invoice invoice;
        await using (var conn = await connections.OpenForTenantAsync(tenantId, ct))
        {
            await using var scope = await connections.BeginAsync(conn, ct);
            invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
            if (invoice.Status != DocumentStatus.Signing || invoice.IssuanceChannel != IssuanceChannel.Integrator)
            {
                throw new DomainException("INVOICE_STATE", $"İstemci imzası tamamlamak için fatura imza aşamasında olmalıdır (mevcut: {invoice.Status}).");
            }

            await scope.Transaction.CommitAsync(ct);
        }

        try
        {
            byte[] finalSignedBytes;
            byte[] unsignedBytes;

            if (signatureValueBytes is { Length: > 0 })
            {
                var stages = await vault.ListAsync(tenantId, invoice.Id, ct);
                var prepStage = stages.LastOrDefault(s => s.Stage == ClientSignPreparedStage)
                    ?? throw new ConflictException("ESIGN_PREPARE_MISSING", "İmzalama hazırlığı bulunamadı; işlemi yeniden başlatın.");
                var preparedRaw = await vault.ReadAsync(tenantId, invoice.Id, prepStage.Sequence, "prepared.xml", ct)
                    ?? throw new ConflictException("ESIGN_PREPARE_MISSING", "Hazırlanan XAdES şablonu okunamadı; işlemi yeniden başlatın.");
                unsignedBytes = await vault.ReadAsync(tenantId, invoice.Id, prepStage.Sequence, "unsigned.xml", ct)
                    ?? ToBytes(ublWriter.Write(invoice));

                using var prepStream = new MemoryStream(preparedRaw);
                var preparedDoc = UblInvoiceReader.LoadSecure(prepStream);
                XadesSigner.ApplyExternalSignatureValue(preparedDoc, signatureValueBytes);
                finalSignedBytes = ToBytes(preparedDoc);
            }
            else if (signedXmlBytes is { Length: > 0 and <= 20 * 1024 * 1024 })
            {
                finalSignedBytes = signedXmlBytes;
                unsignedBytes = ToBytes(ublWriter.Write(invoice));
            }
            else
            {
                throw new ValidationFailedException("ESIGN_PAYLOAD_REQUIRED", "İmza değeri veya imzalı XML gereklidir.", []);
            }

            XmlDocument reloaded;
            try
            {
                using var stream = new MemoryStream(finalSignedBytes);
                reloaded = UblInvoiceReader.LoadSecure(stream);
            }
            catch (Exception ex) when (ex is XmlException or DomainException or XmlSchemaException)
            {
                throw new ValidationFailedException("XML_INVALID", "İmzalanan belge geçerli bir UBL-TR XML dosyası değil.", []);
            }

            var summary = UblInvoiceReader.Read(reloaded);
            var mismatches = PortalDocumentImportService.Compare(invoice, summary, sameEttn: true);
            if (!string.Equals(summary.Id, invoice.DocumentNumber, StringComparison.Ordinal))
            {
                mismatches.Add($"Belge numarası: beklenen '{invoice.DocumentNumber}', belgedeki '{summary.Id}'.");
            }

            if (mismatches.Count > 0)
            {
                throw new ValidationFailedException("ESIGN_DOCUMENT_MISMATCH", "İmzalanan XML hazırlanan fatura ile eşleşmiyor.", mismatches);
            }

            if (!allowDevCertificate)
            {
                var embeddedOwner = ExtractEmbeddedSignerTaxId(reloaded);
                if (!string.Equals(embeddedOwner, invoice.Supplier.TaxId, StringComparison.Ordinal))
                {
                    throw new ForbiddenOperationException(
                        "SIGN_CERT_TAXID_MISMATCH",
                        embeddedOwner is null
                            ? "İmzada yer alan sertifikada VKN/TCKN bulunamadı."
                            : $"İmzada yer alan sertifika ({embeddedOwner}) bu firmaya ({invoice.Supplier.TaxId}) ait değil.");
                }
            }

            var verification = signer.Verify(reloaded);
            ValidateSignedUblOrThrow(reloaded, verification);

            var qrPayload = qr.BuildPayload(invoice);
            return await FinalizeSignedInvoiceAsync(
                tenantId, id, invoice, actor, unsignedBytes, finalSignedBytes, qrPayload, verification, "WebLocalBridgeESign", ct);
        }
        catch (Exception ex)
        {
            await RollbackFailedSigningAsync(tenantId, id, actor, ex.Message);
            throw;
        }
    }

    public async Task<Invoice> CancelClientSignAsync(Guid id, string? reason, CancellationToken ct)
    {
        var (tenantId, actor) = Who();
        await using var signingLock = await connections.AcquireTenantLockAsync(tenantId, $"invoice-sign:{id:N}", ct);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        if (invoice.Status == DocumentStatus.Signing && invoice.IssuanceChannel == IssuanceChannel.Integrator)
        {
            var note = string.IsNullOrWhiteSpace(reason) ? "İstemci E-İmza işlemi kullanıcı tarafından iptal edildi." : reason.Trim();
            await TransitionAsync(scope, invoice, DocumentStatus.Approved, actor, note, ct);
            await AuditAsync(scope, tenantId, actor, "INVOICE_SIGN_CANCELLED", invoice, new { note }, ct);
            await scope.Transaction.CommitAsync(ct);
        }

        return invoice;
    }

    private async Task AllocateDocumentNumberForSigningAsync(
        DbScope scope,
        Microsoft.Data.SqlClient.SqlConnection conn,
        Guid tenantId,
        Invoice invoice,
        Actor actor,
        CancellationToken ct)
    {
        invoice.AccessCode ??= AccessCode.New();
        if (invoice.DocumentNumber is null)
        {
            var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Kiracı bulunamadı.");
            var prefix = (invoice.DocumentType == EDocumentType.EFatura ? tenant.EFaturaPrefix
                : invoice.InternetSale is null ? tenant.EArsivPrefix
                : tenant.EArsivInternetPrefix ?? throw new ValidationFailedException(
                    "EARSIV_INTERNET_PREFIX_REQUIRED",
                    "İnternet satışlarında ayrı bir e-Arşiv serisi kullanılır. Firma bilgilerinden internet satış serisini tanımlayıp yeniden imzalayın.",
                    [])).Trim().ToUpperInvariant();
            if (prefix is "TSL" or "GIB")
            {
                throw new ValidationFailedException(
                    "INVOICE_PREFIX_RESERVED",
                    "GİB e-Arşiv Teknik Kılavuzu (v1.19, Bölüm 6) gereği 'GIB' birim kodu yalnızca GİB Portal tarafından kullanılabilir; 'TSL' ise taslak önekidir. Firma ayarlarından farklı bir 3 haneli seri tanımlayın.",
                    []);
            }

            var number = await numbers.AllocateAsync(
                new DocumentSeriesKey(tenantId, invoice.DocumentType.ToString(), prefix, invoice.IssueDate.Year), conn, scope.Transaction, ct);
            invoice.DocumentNumber = number.Value;
        }

        await TransitionAsync(scope, invoice, DocumentStatus.Signing, actor, $"Belge no: {invoice.DocumentNumber}", ct);
        await AuditAsync(scope, tenantId, actor, "INVOICE_NUMBER_ASSIGNED", invoice, new { invoice.DocumentNumber }, ct);
    }

    private void ValidateSignedUblOrThrow(XmlDocument reloaded, SignatureVerification verification)
    {
        var validationIssues = ublValidator.Validate(reloaded, requireSignature: true)
            .Where(i => i.Severity == FindingSeverity.Error)
            .ToList();
        var problems = validationIssues
            .Select(i => $"{i.Code}: {i.Message}")
            .ToList();
        if (!verification.IsValid)
        {
            problems.Add("SIGNATURE: " + verification.Problem);
        }

        if (problems.Count > 0)
        {
            var onlySchematron = verification.IsValid
                && validationIssues.Count > 0
                && validationIssues.All(i => i.Code.StartsWith("UBL-SCHEMATRON", StringComparison.OrdinalIgnoreCase));
            throw new ValidationFailedException(
                onlySchematron ? "UBL_SCHEMATRON_FAILED" : "UBL_INVALID",
                onlySchematron
                    ? "İmzalı UBL belgesi GİB Schematron iş kurallarından geçemedi."
                    : "İmzalı UBL belgesi doğrulanamadı.",
                problems);
        }
    }

    private async Task<Invoice> FinalizeSignedInvoiceAsync(
        Guid tenantId,
        Guid id,
        Invoice invoice,
        Actor actor,
        byte[] unsignedBytes,
        byte[] signedBytes,
        string qrPayload,
        SignatureVerification verification,
        string channel,
        CancellationToken ct)
    {
        var manifest = await vault.StoreAsync(
            tenantId,
            invoice.Id,
            invoice.IssueDate.Year,
            SignedStage,
            [
                new EvidenceItem("invoice.json", "application/json", JsonDefaults.SerializeToUtf8(invoice, indented: true)),
                new EvidenceItem("decision.json", "application/json", JsonDefaults.SerializeToUtf8(invoice.Decision, indented: true)),
                new EvidenceItem("unsigned.xml", "application/xml", unsignedBytes),
                new EvidenceItem("signed.xml", "application/xml", signedBytes),
                new EvidenceItem("qr.json", "application/json", Encoding.UTF8.GetBytes(qrPayload)),
                new EvidenceItem("qr.png", "image/png", qr.RenderPng(qrPayload)),
            ],
            RetentionClass.VukDocument,
            ct);

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        invoice = await LoadForUpdateAsync(scope, tenantId, id, ct);
        Require(invoice, DocumentStatus.Signing);
        invoice.SignedXmlSha256 = Hashing.Sha256Hex(signedBytes);
        invoice.SignedBy = actor.UserId;
        invoice.SignedAt = clock.UtcNow;
        invoice.LastError = null;
        await TransitionAsync(scope, invoice, DocumentStatus.Signed, actor, null, ct);
        if (providers.IntegratorAvailable)
        {
            await TransitionAsync(scope, invoice, DocumentStatus.Queued, actor, null, ct);
        }

        await AuditAsync(scope, tenantId, actor, "INVOICE_SIGNED", invoice, new
        {
            invoice.DocumentNumber,
            invoice.SignedXmlSha256,
            manifest.ManifestHash,
            signer = verification.SignerSubject,
            channel,
            qrStandard = QrCodeService.StandardVersion,
        }, ct);
        await scope.Transaction.CommitAsync(ct);
        wakeup.PulseDispatcher();
        wakeup.PulseMessaging();
        return invoice;
    }

    private async Task RollbackFailedSigningAsync(Guid tenantId, Guid id, Actor actor, string message)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var conn = await connections.OpenForTenantAsync(tenantId, deadline.Token);
        await using var scope = await connections.BeginAsync(conn, deadline.Token);
        var current = await LoadForUpdateAsync(scope, tenantId, id, deadline.Token);
        if (current.Status == DocumentStatus.Signing)
        {
            current.LastError = message;
            await TransitionAsync(scope, current, DocumentStatus.Approved, actor, "İmza başarısız", deadline.Token);
            await AuditAsync(scope, tenantId, actor, "INVOICE_SIGN_FAILED", current, null, deadline.Token, "Failure", message);
            await scope.Transaction.CommitAsync(deadline.Token);
        }
    }

    private static string? ExtractEmbeddedSignerTaxId(XmlDocument document)
    {
        var nodes = document.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);
        if (nodes.Count != 1) return null;
        var signed = new SignedXml(document);
        signed.LoadXml((XmlElement)nodes[0]!);
        foreach (var data in signed.KeyInfo.OfType<KeyInfoX509Data>())
        {
            if (data.Certificates is null) continue;
            foreach (var cert in data.Certificates.OfType<X509Certificate2>())
            {
                using (cert)
                {
                    return XadesSigner.OwnerTaxId(cert);
                }
            }
        }

        return null;
    }
}
