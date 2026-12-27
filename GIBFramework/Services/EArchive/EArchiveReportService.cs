using System.IO.Compression;
using GIBFramework.DAL;
using GIBFramework.DAL.EArchive;
using GIBFramework.DAL.Invoices;
using GIBFramework.DAL.Tenants;
using GIBFramework.Infrastructure.Providers;
using GIBFramework.Models.Audit;
using GIBFramework.Models.Evidence;
using GIBFramework.Services.Invoices;
using GIBFramework.Services.Messaging;
using GIBFramework.Services.Providers;
using GIBFramework.Services.Signing;

namespace GIBFramework.Services.EArchive;

public sealed record EArchiveReportPage(IReadOnlyList<EArchiveReport> Items, int Total, int Page, int PageSize);

public sealed record EArchiveOverview(bool Enabled, string? Reason, IReadOnlyList<EArchivePendingDay> PendingDays);

/// <summary>
/// GİB'e günlük e-Arşiv raporu: belgeleri bölümlere ayırır, raporu üretip imzalar, gönderir ve sonucunu izler.
/// İmzalanan paket değişmeden saklanır; belirsiz sonuçta yalnız aynı paket, aynı kimlikle yeniden gönderilir (GİB tekrarını 004 ile bildirir).
/// </summary>
public sealed class EArchiveReportService(
    SqlConnectionFactory connections,
    EArchiveReportRepository reports,
    IInvoiceRepository invoices,
    ITenantRepository tenants,
    GibConnectionResolver resolver,
    ProviderRegistry providers,
    EArchiveLinkPolicy links,
    InvoiceDocumentService documents,
    EArchiveReportValidator validator,
    ArchiveSigner signer,
    IXmlSigner certificate,
    GibDirectSoapClient gib,
    IEvidenceVault vault,
    IAuditTrail audit,
    IClock clock)
{
    /// <summary>Bir bölümdeki en fazla kayıt; açık rapor boyutu GİB'in 100 MB sınırının çok altında kalır.</summary>
    public const int MaxRecordsPerSection = 10_000;

    private const string Lock = "earsiv-report";
    private const string Entity = "EArchiveReport";

    public async Task<EArchiveOverview> OverviewAsync(Guid tenantId, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        var pending = await reports.PendingAsync(conn, tenantId, resolver.Environment, clock.TurkeyToday, null, ct);
        var days = pending.GroupBy(e => e.Day).OrderBy(g => g.Key).Select(g => new EArchivePendingDay(
            g.Key, g.Key.AddDays(1), g.Key.AddDays(1) < clock.TurkeyToday,
            g.Count(e => e.Kind == EArchiveItemKind.Invoice), g.Count(e => e.Kind == EArchiveItemKind.Cancellation), g.Count(e => e.Kind == EArchiveItemKind.Objection),
            g.Any(e => e.PreviouslyRejected))).ToList();
        var reason = await DisabledReasonAsync(tenantId, ct);
        return new EArchiveOverview(reason is null, reason, days);
    }

    public async Task<EArchiveReportPage> ListAsync(Guid tenantId, EArchiveReportStatus? status, Guid? invoiceId, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Clamp(page, 1, 100_000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        var (items, total) = await reports.ListAsync(conn, tenantId, status, invoiceId, page, pageSize, ct);
        return new EArchiveReportPage(items, total, page, pageSize);
    }

    public async Task<EArchiveReport> GetAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        return await reports.GetAsync(conn, tenantId, id, ct) ?? throw new NotFoundException("e-Arşiv raporu bulunamadı.");
    }

    public async Task<IReadOnlyList<EArchiveReportItemView>> ItemsAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        _ = await GetAsync(tenantId, id, ct);
        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        return await reports.ItemsAsync(conn, tenantId, id, 500, ct);
    }

    public async Task<byte[]> ReadXmlAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        var report = await GetAsync(tenantId, id, ct);
        using var zip = new ZipArchive(new MemoryStream(await PackageAsync(report, ct)), ZipArchiveMode.Read);
        await using var entry = zip.Entries.Single().Open();
        var xml = new MemoryStream();
        await entry.CopyToAsync(xml, ct);
        return xml.ToArray();
    }

    /// <summary>Geçmiş bir günün raporlanmamış kayıtlarını bir veya daha çok bölüme ayırır. İmza ve gönderim ayrı adımdır.</summary>
    public async Task<IReadOnlyList<EArchiveReport>> CreateAsync(Guid tenantId, DateOnly day, Actor actor, CancellationToken ct)
    {
        if (day >= clock.TurkeyToday)
        {
            throw new ValidationFailedException("EARSIV_REPORT_DAY_OPEN", "Rapor yalnız tamamlanmış günler için hazırlanabilir; bugünün raporu yarın gönderilir.", []);
        }
        if (await DisabledReasonAsync(tenantId, ct) is { } reason)
        {
            throw new ValidationFailedException("EARSIV_CONNECTION_REQUIRED", reason, []);
        }

        await using var guard = await connections.AcquireTenantLockAsync(tenantId, Lock, ct);
        var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");
        var connection = await resolver.ResolveAsync(tenantId, tenant.Profile.TaxId, EDocumentType.EArsiv, ct)
            ?? throw new ValidationFailedException("EARSIV_CONNECTION_REQUIRED", "Etkin ve varsayılan bir 'GİB Doğrudan e-Arşiv' bağlantı profili yok.", []);

        await using var conn = await connections.OpenForTenantAsync(tenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        var events = await reports.PendingAsync(conn, tenantId, connection.Environment, clock.TurkeyToday, day, ct, scope.Transaction);
        if (events.Count == 0)
        {
            throw new ConflictException("EARSIV_REPORT_EMPTY", $"{day:dd.MM.yyyy} günü için rapora yazılmamış e-Arşiv kaydı yok.");
        }

        var created = new List<EArchiveReport>();
        var section = await reports.NextSectionAsync(scope, tenantId, day, ct);
        foreach (var chunk in events.Chunk(MaxRecordsPerSection))
        {
            var report = new EArchiveReport
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                PeriodDate = day,
                SectionNo = section++,
                TaxId = tenant.Profile.TaxId,
                Status = EArchiveReportStatus.Preparing,
                Connection = connection,
                InvoiceCount = chunk.Count(e => e.Kind == EArchiveItemKind.Invoice),
                CancellationCount = chunk.Count(e => e.Kind == EArchiveItemKind.Cancellation),
                ObjectionCount = chunk.Count(e => e.Kind == EArchiveItemKind.Objection),
                NextAttemptAt = clock.UtcNow,
                CreatedBy = actor.UserId,
                CreatedAt = clock.UtcNow,
                UpdatedAt = clock.UtcNow,
            };
            await reports.InsertAsync(scope, report, chunk, ct);
            await AuditAsync(scope, report, actor, "EARSIV_REPORT_CREATED", ct);
            created.Add(report);
        }
        await scope.Transaction.CommitAsync(ct);
        return created;
    }

    /// <summary>Raporu bulunduğu durumdan bir sonraki sonuca taşır: imzalar, gönderir veya GİB'deki durumunu sorar.</summary>
    public async Task<EArchiveReport> AdvanceAsync(Guid tenantId, Guid id, Actor actor, CancellationToken ct)
    {
        await using var guard = await connections.AcquireTenantLockAsync(tenantId, Lock, ct);
        var report = await GetAsync(tenantId, id, ct);
        if (report.Status is EArchiveReportStatus.Accepted or EArchiveReportStatus.Rejected) return report;
        // Bağlantı kapatılmış veya ortam değişmişse hazır rapor yanlış hedefe gönderilmez.
        if (await DisabledReasonAsync(tenantId, ct) is { } reason) throw new ValidationFailedException("EARSIV_CONNECTION_REQUIRED", reason, []);
        if (report.Connection.Environment != resolver.Environment)
        {
            throw new ValidationFailedException("EARSIV_CONNECTION_REQUIRED",
                $"Rapor GİB {report.Connection.Environment} ortamı için hazırlandı; sunucu şimdi {resolver.Environment} ortamında.", []);
        }

        // Daha önce belirsiz kalan paket GİB'de olabilir; yeni bir hata bu bilgiyi silmez.
        var ambiguous = report.Status is EArchiveReportStatus.Sending or EArchiveReportStatus.Unknown;
        try
        {
            if (report.Status == EArchiveReportStatus.Preparing) await PrepareAsync(report, actor, ct);
            if (report.Status == EArchiveReportStatus.Ready) return await SendAsync(report, actor, ct);
            return await RefreshAsync(report, actor, ct);
        }
        catch (Exception ex) when (ex is DomainException or ValidationFailedException or ForbiddenOperationException or ProviderUnavailableException)
        {
            // Çağrının sonucu belirsizse kayıt Sending durumunda kalmaz; durum sorgusuyla kesinleşir.
            if (report.Status == EArchiveReportStatus.Sending)
            {
                report.Status = !ambiguous && ex is ProviderUnavailableException or ValidationFailedException or ForbiddenOperationException
                    ? EArchiveReportStatus.Ready : EArchiveReportStatus.Unknown;
            }
            report.LastError = ex is ValidationFailedException { Details.Count: > 0 } failed ? $"{ex.Message} {string.Join(" ", failed.Details.Take(5))}" : ex.Message;
            report.AttemptCount++;
            report.NextAttemptAt = clock.UtcNow + Backoff(report.AttemptCount);
            await SaveAsync(report, actor, "EARSIV_REPORT_FAILED", CancellationToken.None, "Failure");
            throw;
        }
    }

    /// <summary>GİB'e hiç ulaşmamış raporu bırakır; kayıtları yeni bir rapora alınabilir.</summary>
    public async Task<EArchiveReport> DiscardAsync(Guid tenantId, Guid id, Actor actor, CancellationToken ct)
    {
        await using var guard = await connections.AcquireTenantLockAsync(tenantId, Lock, ct);
        var report = await GetAsync(tenantId, id, ct);
        if (report.Status is not (EArchiveReportStatus.Preparing or EArchiveReportStatus.Ready) || report.SentAt is not null)
        {
            throw new ConflictException("EARSIV_REPORT_STATE", "Yalnız GİB'e gönderilmemiş rapor iptal edilebilir.");
        }
        report.Status = EArchiveReportStatus.Rejected;
        report.CompletedAt = clock.UtcNow;
        report.NextAttemptAt = null;
        report.LastError = "Rapor gönderilmeden iptal edildi.";
        await SaveAsync(report, actor, "EARSIV_REPORT_DISCARDED", ct);
        return report;
    }

    /// <summary>Tamamlanan günlerin raporlarını oluşturur. Reddedilmiş kaydı olan gün kullanıcı kararını bekler.</summary>
    public async Task CreateDueAsync(Guid tenantId, CancellationToken ct)
    {
        var overview = await OverviewAsync(tenantId, ct);
        if (!overview.Enabled) return;
        foreach (var day in overview.PendingDays.Where(d => !d.RequiresManualReport))
        {
            await CreateAsync(tenantId, day.Date, Actor.System, ct);
        }
    }

    private async Task PrepareAsync(EArchiveReport report, Actor actor, CancellationToken ct)
    {
        links.EnsurePublic();
        certificate.EnsureCertificateBelongsTo(report.TaxId);

        var records = new Dictionary<Guid, Invoice>();
        var issued = new List<Invoice>();
        var cancelled = new List<EArchiveCancellation>();
        var objected = new List<EArchiveObjection>();
        await using (var conn = await connections.OpenForTenantAsync(report.TenantId, ct))
        {
            foreach (var item in await reports.EventsAsync(conn, report, ct))
            {
                if (!records.TryGetValue(item.InvoiceId, out var invoice))
                {
                    invoice = await invoices.GetAsync(conn, report.TenantId, item.InvoiceId, ct) ?? throw new NotFoundException("Rapordaki fatura bulunamadı.");
                    records[item.InvoiceId] = invoice;
                }
                if (item.Kind == EArchiveItemKind.Invoice)
                {
                    issued.Add(invoice);
                    continue;
                }
                var action = (await invoices.GetActionsAsync(conn, report.TenantId, item.InvoiceId, ct)).Single(a => a.Id == item.ActionId);
                if (item.Kind == EArchiveItemKind.Cancellation) cancelled.Add(new EArchiveCancellation(invoice, report.PeriodDate));
                else objected.Add(new EArchiveObjection(invoice, action));
            }
        }

        var document = EArchiveReportWriter.Write(report, issued, cancelled, objected, i => documents.SignedXmlLink(i.TenantId, i.Id));
        // Resmî kurallar, ücretli zaman damgası istenmeden önce denetlenir; imza sonrası belge bir kez daha doğrulanır.
        var signed = await signer.SignAsync(document, "baslik", "Rapor_" + report.Id.ToString("N"), EnsureValid, ct);
        EnsureValid(signed);

        var package = Pack(report.Id, signed);
        var manifest = await vault.StoreAsync(report.TenantId, report.Id, report.PeriodDate.Year, "earsiv-report",
            [new EvidenceItem(report.Id.ToString("D") + ".zip", "application/zip", package)], RetentionClass.VukDocument, ct);
        report.PackageSha256 = Hashing.Sha256Hex(package);
        report.VaultSequence = manifest.Sequence;
        report.SignedAt = clock.UtcNow;
        report.Status = EArchiveReportStatus.Ready;
        report.LastError = null;
        report.AttemptCount = 0;
        report.NextAttemptAt = clock.UtcNow;
        await SaveAsync(report, actor, "EARSIV_REPORT_SIGNED", ct);
    }

    private void EnsureValid(byte[] xml)
    {
        if (validator.Validate(xml) is { Count: > 0 } problems)
        {
            throw new ValidationFailedException("EARSIV_REPORT_INVALID", "e-Arşiv raporu GİB'in şema veya Schematron kurallarına uymuyor; gönderilmedi.", problems);
        }
    }

    private async Task<EArchiveReport> SendAsync(EArchiveReport report, Actor actor, CancellationToken ct)
    {
        var ambiguous = report.Status is EArchiveReportStatus.Sending or EArchiveReportStatus.Unknown;
        var package = await PackageAsync(report, ct);
        var resolvedEndpoint = GibDirectSoapClient.ResolveEArsivEndpoint(report.Connection.Environment, report.Connection.Endpoint);
        report.Status = EArchiveReportStatus.Sending;
        report.UpdatedAt = clock.UtcNow;
        report.NextAttemptAt = clock.UtcNow.AddMinutes(10);
        await SaveAsync(report, actor, "EARSIV_REPORT_SENDING", ct);

        // İstek yola çıktıktan sonra çağıranın bağlantısının kopması sonucu yarıda bırakmaz.
        var result = await gib.SendDocumentFileAsync(report.Connection.Environment, report.Id.ToString("D") + ".zip", package, resolvedEndpoint, CancellationToken.None);
        await vault.StoreAsync(report.TenantId, report.Id, report.PeriodDate.Year, "earsiv-send",
            [new EvidenceItem("response.xml", "application/soap+xml", result.RawResponse)], RetentionClass.SpecialIntegratorLog, CancellationToken.None);

        var message = result.ReturnMessage ?? result.FaultMessage;
        report.GibMessage = message;
        report.GibCode = LeadingCode(result.ReturnMessage) ?? result.FaultCode;
        report.LastError = null;
        if (result.Outcome == SendOutcome.Accepted || (result.Outcome == SendOutcome.Unknown && result.FaultCode is null && report.GibCode == 4))
        {
            report.Status = EArchiveReportStatus.Processing;
            report.SentAt ??= clock.UtcNow;
            report.AttemptCount = 0;
            report.NextAttemptAt = clock.UtcNow.AddMinutes(5);
        }
        else if (result.Outcome == SendOutcome.Rejected)
        {
            // Paket kaydedilmedi. 001 yetki, 007 ve 008 GİB tarafındaki geçici hata: aynı paket sonra yeniden gönderilir. Diğerleri paketin kendisine aittir.
            var retry = report.GibCode is 1 or 7 or 8;
            report.Status = !retry ? EArchiveReportStatus.Rejected : ambiguous ? EArchiveReportStatus.Unknown : EArchiveReportStatus.Ready;
            report.LastError = "GİB paketi kaydetmedi: " + message;
            report.AttemptCount++;
            report.CompletedAt = retry ? null : clock.UtcNow;
            report.NextAttemptAt = retry ? clock.UtcNow + Backoff(report.AttemptCount) : null;
        }
        else
        {
            report.Status = EArchiveReportStatus.Unknown;
            report.LastError = "GİB'in yanıtı gönderimin sonucunu göstermiyor; durum sorgusuyla kesinleşecek.";
            report.AttemptCount++;
            report.NextAttemptAt = clock.UtcNow + Backoff(report.AttemptCount);
        }
        await SaveAsync(report, actor, "EARSIV_REPORT_SENT", CancellationToken.None, report.Status == EArchiveReportStatus.Rejected ? "Failure" : "Success");
        return report;
    }

    private async Task<EArchiveReport> RefreshAsync(EArchiveReport report, Actor actor, CancellationToken ct)
    {
        var status = await gib.GetBatchStatusAsync(report.Connection.Environment, report.Id.ToString("D"), report.Connection.Endpoint, ct);
        if (!status.IsQueuedOrProcessing && !status.IsFinalSuccess && !status.IsFailed)
        {
            if (status.FaultCode is null && status.FaultMessage is null && report.Status is EArchiveReportStatus.Unknown or EArchiveReportStatus.Sending)
            {
                // GİB paketi tanımıyor. Aynı kimlikli paket yeniden gönderilir; ulaşmışsa GİB 004 döndürür ve mükerrer kayıt oluşmaz.
                return await SendAsync(report, actor, ct);
            }
            report.LastError = $"GİB durum sorgusu tanınmayan bir yanıt döndürdü: {status.DurumKodu} {status.DurumAciklama}";
            report.AttemptCount++;
            report.NextAttemptAt = clock.UtcNow + Backoff(report.AttemptCount);
            if (report.Status == EArchiveReportStatus.Sending) report.Status = EArchiveReportStatus.Unknown;
            await SaveAsync(report, actor, "EARSIV_REPORT_STATUS", ct, "Failure");
            return report;
        }

        report.GibCode = status.DurumKodu;
        report.GibMessage = status.DurumAciklama;
        report.SentAt ??= clock.UtcNow;
        report.LastError = null;
        report.AttemptCount = 0;
        if (status.IsFinalSuccess)
        {
            report.Status = EArchiveReportStatus.Accepted;
            report.CompletedAt = clock.UtcNow;
            report.NextAttemptAt = null;
        }
        else if (status.IsQueuedOrProcessing || status.DurumKodu == 150)
        {
            // 150: aynı kimlikli paket zaten GİB'de; ilk paketin sonucu beklenir, kayıtlar serbest bırakılmaz.
            report.Status = EArchiveReportStatus.Processing;
            report.NextAttemptAt = clock.UtcNow.AddMinutes(15);
        }
        else
        {
            report.Status = EArchiveReportStatus.Rejected;
            report.CompletedAt = clock.UtcNow;
            report.NextAttemptAt = null;
            report.LastError = $"GİB raporu işlemedi ({status.DurumKodu}): {status.DurumAciklama}";
        }
        await SaveAsync(report, actor, "EARSIV_REPORT_STATUS", ct, report.Status == EArchiveReportStatus.Rejected ? "Failure" : "Success");
        return report;
    }

    private async Task<string?> DisabledReasonAsync(Guid tenantId, CancellationToken ct)
    {
        if (providers.Active is not GibDirectProvider || !providers.IntegratorAvailable)
        {
            return "Bu sunucuda GİB doğrudan entegrasyonu etkin değil; e-Arşiv raporu hazırlanmaz ve gönderilmez.";
        }
        var tenant = await tenants.GetAsync(tenantId, ct) ?? throw new NotFoundException("Firma bulunamadı.");
        return await resolver.ResolveAsync(tenantId, tenant.Profile.TaxId, EDocumentType.EArsiv, ct) is null
            ? "Etkin ve varsayılan bir 'GİB Doğrudan e-Arşiv' bağlantı profili yok. GİB Bağlantıları ekranından tanımlayın."
            : null;
    }

    private async Task<byte[]> PackageAsync(EArchiveReport report, CancellationToken ct)
    {
        if (report.VaultSequence is not { } sequence) throw new ConflictException("EARSIV_REPORT_STATE", "Rapor henüz imzalanmadı.");
        var package = await vault.ReadAsync(report.TenantId, report.Id, sequence, report.Id.ToString("D") + ".zip", ct);
        return package is not null && string.Equals(Hashing.Sha256Hex(package), report.PackageSha256, StringComparison.OrdinalIgnoreCase)
            ? package
            : throw new DomainException("EARSIV_PACKAGE_CORRUPT", "Saklanan rapor paketi bulunamadı veya özeti kayıtla uyuşmuyor; gönderilmedi.");
    }

    private async Task SaveAsync(EArchiveReport report, Actor actor, string action, CancellationToken ct, string result = "Success")
    {
        report.UpdatedAt = clock.UtcNow;
        await using var conn = await connections.OpenForTenantAsync(report.TenantId, ct);
        await using var scope = await connections.BeginAsync(conn, ct);
        await reports.UpdateAsync(scope, report, ct);
        await AuditAsync(scope, report, actor, action, ct, result);
        await scope.Transaction.CommitAsync(ct);
    }

    private Task AuditAsync(DbScope scope, EArchiveReport report, Actor actor, string action, CancellationToken ct, string result = "Success")
    {
        var entry = new AuditEntry(action, Entity, report.Id.ToString(), result,
            new { report.PeriodDate, report.SectionNo, status = report.Status.ToString(), report.GibCode, report.PackageSha256 }, report.LastError);
        return actor.IsSystem ? audit.AppendSystemAsync(report.TenantId, entry, scope, ct) : audit.AppendAsync(entry, scope, ct);
    }

    internal static byte[] Pack(Guid id, byte[] xml)
    {
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = zip.CreateEntry(id.ToString("D") + ".xml", CompressionLevel.Optimal).Open();
            entry.Write(xml);
        }
        return output.ToArray();
    }

    private static int? LeadingCode(string? value)
    {
        var digits = new string((value ?? string.Empty).Trim().TakeWhile(char.IsAsciiDigit).ToArray());
        return int.TryParse(digits, out var code) ? code : null;
    }

    private static TimeSpan Backoff(int attempts) => TimeSpan.FromMinutes(Math.Min(360, 10 * Math.Pow(2, Math.Clamp(attempts - 1, 0, 6))));
}
