namespace GIBFramework.Models.Invoices;

public enum EArchiveReportStatus
{
    /// <summary>Kayıtlar rapora ayrıldı; imza ve zaman damgası bekliyor.</summary>
    Preparing,

    /// <summary>İmzalı paket saklandı, gönderilmeye hazır.</summary>
    Ready,

    /// <summary>GİB çağrısı başladı, sonucu henüz yazılmadı.</summary>
    Sending,

    /// <summary>Paket GİB'e ulaşmış olabilir; sonuç durum sorgusuyla kesinleşir.</summary>
    Unknown,

    /// <summary>GİB paketi kaydetti, işliyor.</summary>
    Processing,
    Accepted,

    /// <summary>GİB reddetti veya kullanıcı vazgeçti; kayıtlar yeni rapor için serbesttir.</summary>
    Rejected,
}

public enum EArchiveItemKind
{
    Invoice,
    Cancellation,
    Objection,
}

public sealed class EArchiveReport
{
    /// <summary>Hem raporNo hem GİB paket kimliği.</summary>
    public Guid Id { get; init; }

    public Guid TenantId { get; init; }

    public DateOnly PeriodDate { get; init; }

    public int SectionNo { get; init; }

    public string TaxId { get; init; } = string.Empty;

    public EArchiveReportStatus Status { get; set; }

    public required GibConnection Connection { get; init; }

    public int InvoiceCount { get; init; }

    public int CancellationCount { get; init; }

    public int ObjectionCount { get; init; }

    public string? PackageSha256 { get; set; }

    public int? VaultSequence { get; set; }

    public DateTimeOffset? SignedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public int? GibCode { get; set; }

    public string? GibMessage { get; set; }

    public string? LastError { get; set; }

    public int AttemptCount { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    public string CreatedBy { get; init; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>GİB'e bildirim için son gün: raporun ait olduğu günü izleyen gün.</summary>
    public DateOnly Deadline => PeriodDate.AddDays(1);
}

/// <summary>Rapora girecek belge olayı: düzenlenen fatura, iptal veya itiraz.</summary>
public sealed record EArchiveEvent(EArchiveItemKind Kind, Guid InvoiceId, Guid? ActionId, DateOnly Day, string? DocumentNumber, bool PreviouslyRejected);

public sealed record EArchivePendingDay(DateOnly Date, DateOnly Deadline, bool Overdue, int Invoices, int Cancellations, int Objections, bool RequiresManualReport);

public sealed record EArchiveReportItemView(EArchiveItemKind Kind, Guid InvoiceId, string? DocumentNumber, string? CustomerTitle, decimal PayableAmount, string Currency);
