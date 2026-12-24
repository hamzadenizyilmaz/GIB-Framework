using GIBFramework.DAL.TaxOffices;
using GIBFramework.Models.Audit;
using GIBFramework.Models.TaxOffices;

namespace GIBFramework.Services.TaxOffices;

public sealed record TaxOfficeImportResult(StoredSnapshot Stored, IReadOnlyList<string> Warnings);

public sealed class TaxOfficeImportService(ITaxOfficeRepository repository, IAuditTrail audit, ITenantContext context, IClock clock)
{
    public static readonly Guid PlatformTenantId = Guid.Empty;

    public async Task<TaxOfficeImportResult> ImportAsync(byte[] content, string fileName, Uri sourceUrl, DateOnly? publishedAt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fileName);
        var user = context.RequireUser();
        var isPdf = fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

        IReadOnlyList<TaxOfficeRecord> records;
        var warnings = new List<string>();
        string parserVersion;
        var errors = new List<string>();
        if (isPdf)
        {
            using var pdfStream = new MemoryStream(content);
            var parsed = TaxOfficePdfParser.Parse(pdfStream);
            records = parsed.Records;
            warnings.AddRange(parsed.Warnings);
            parserVersion = TaxOfficePdfParser.ParserVersion;
        }
        else
        {
            using var csvStream = new MemoryStream(content);
            using var reader = new StreamReader(csvStream);
            try { records = TaxOfficeCsvParser.Parse(reader); }
            catch (FormatException ex) { errors.Add(ex.Message); records = []; }
            parserVersion = TaxOfficeCsvParser.ParserVersion;
        }

        var previous = await repository.GetLatestAppliedSnapshotIdAsync(ct);
        var catalog = TaxOfficeCatalog.Load(await repository.GetAllVersionsAsync(ct));
        errors.AddRange(TaxOfficeDiffer.Validate([.. records]));
        var diff = errors.Count > 0 ? new TaxOfficeDiff([]) : TaxOfficeDiffer.Diff(catalog.CurrentRecords(clock.TurkeyToday), records);
        var snapshot = TaxOfficeSourceSnapshot.Create(
            sourceUrl,
            isPdf ? "GIB_PDF" : "CSV",
            publishedAt,
            clock.UtcNow,
            Hashing.Sha256Hex(content),
            parserVersion,
            records.Count,
            previous,
            user);


        if (records.Count == 0)
        {
            errors.Add("Dosyadan hiç vergi dairesi kaydı çıkarılamadı.");
        }

        snapshot.MarkValidated(errors);
        var stored = new StoredSnapshot(snapshot, records, diff, null);
        await repository.InsertSnapshotAsync(stored, ct);
        await audit.AppendSystemAsync(PlatformTenantId, new AuditEntry("TAX_OFFICE_SNAPSHOT_IMPORTED", "TaxOfficeSnapshot", snapshot.Id.ToString(),
            snapshot.ValidationStatus == SnapshotValidationStatus.Validated ? "Success" : "Failure",
            new { by = user, snapshot.Sha256, records = records.Count, added = diff.Count(TaxOfficeChangeKind.Added), closed = diff.Count(TaxOfficeChangeKind.Closed), errors = errors.Count }),
            null, ct);
        return new TaxOfficeImportResult(stored, warnings);
    }

    public async Task<StoredSnapshot> ApproveAsync(Guid snapshotId, DateOnly effectiveFrom, CancellationToken ct)
    {
        var user = context.RequireUser();
        var stored = await repository.GetSnapshotAsync(snapshotId, ct) ?? throw new NotFoundException("Snapshot bulunamadı.");
        stored.Snapshot.Approve(user, clock.UtcNow);

        var catalog = TaxOfficeCatalog.Load(await repository.GetAllVersionsAsync(ct));
        if (effectiveFrom == DateOnly.MinValue || stored.Snapshot.PreviousSnapshotId != await repository.GetLatestAppliedSnapshotIdAsync(ct))
            throw new ConflictException("SNAPSHOT_STALE", "Başlangıç listesi değişti. Verileri yeniden içe aktarın.");
        var diff = TaxOfficeDiffer.Diff(catalog.CurrentRecords(effectiveFrom.AddDays(-1)), stored.Records);
        if (!diff.Changes.OrderBy(x => x.GibCode).SequenceEqual(stored.Diff.Changes.OrderBy(x => x.GibCode)))
            throw new ConflictException("SNAPSHOT_DIFF", "Yürürlük tarihindeki fark onaylanan liste ile eşleşmiyor.");
        var result = catalog.Apply(stored.Snapshot, diff, effectiveFrom);
        await repository.PersistApprovalAsync(stored.Snapshot, effectiveFrom, result, ct);
        await audit.AppendSystemAsync(PlatformTenantId, new AuditEntry("TAX_OFFICE_SNAPSHOT_APPLIED", "TaxOfficeSnapshot", snapshotId.ToString(), "Success",
            new { by = user, effectiveFrom, added = result.Added.Count, closed = result.Closed.Count }), null, ct);
        return stored with { Diff = diff, EffectiveFrom = effectiveFrom };
    }
}
