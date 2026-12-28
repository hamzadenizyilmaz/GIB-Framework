namespace GIBFramework.Models.Signing;

public enum SigningMethod
{
    Device,
    Server,
}

public enum SigningJobStatus
{
    Waiting,
    Signing,
    Failed,
    Signed,
    Cancelled,
}

public sealed record SigningPolicy(
    Guid TenantId,
    SigningMethod Method,
    SigningKeyReference? Key,
    string? KeyApprovedBy,
    DateTimeOffset? KeyApprovedAt,
    int? KeyNoticeDays,
    bool AutoApprove,
    decimal? AutoApproveLimit,
    string? UpdatedBy,
    DateTimeOffset? UpdatedAt)
{
    public static SigningPolicy Default(Guid tenantId) => new(tenantId, SigningMethod.Device, null, null, null, null, false, null, null, null);
}

public sealed record SigningJob(
    Guid Id,
    Guid InvoiceId,
    SigningJobStatus Status,
    string? Channel,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    Guid? DeviceId,
    string? SignerSubject,
    string? SignedBy,
    string? ErrorCode,
    string? Error,
    string RequestedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedAt,
    string? DocumentNumber,
    string? DraftNumber,
    string? CustomerTitle,
    string DocumentType,
    DateOnly IssueDate,
    decimal PayableAmount,
    string Currency);

public sealed record SigningJobLease(Guid Id, Guid InvoiceId, Guid LeaseId, int Attempts);

public sealed record SigningJobPage(IReadOnlyList<SigningJob> Items, int Total, int Page, int PageSize);

public sealed record SigningJobCounts(int Waiting, int Signing, int Failed);

public sealed record DeviceCertificate(
    string Thumbprint,
    string Subject,
    string? OwnerTaxId,
    string? Algorithm,
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo);

public sealed record SigningDevice(
    Guid Id,
    string UserId,
    string Name,
    string? AppVersion,
    IReadOnlyList<DeviceCertificate> Certificates,
    int? NoticeDays,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    string? RevokedBy,
    DateTimeOffset? RevokedAt);
