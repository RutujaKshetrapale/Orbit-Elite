using AuditService.Domain.Entities;

namespace AuditService.Application.Abstractions;

public sealed record AuditAppendResult(
    AuditEvent Event,
    bool AlreadyExisted);

public sealed record PagedAuditResult(
    IReadOnlyList<AuditEvent> Items,
    string? NextCursor,
    int Limit);

public interface IAuditRepository
{
    Task<AuditAppendResult> AppendAsync(AuditEvent auditEvent, CancellationToken cancellationToken);

    Task<PagedAuditResult> QueryByResourceAsync(
        string resourceType,
        string resourceId,
        int limit,
        string? cursor,
        CancellationToken cancellationToken);

    Task<PagedAuditResult> QueryByDateBucketAsync(
        string dateBucketUtc,
        int limit,
        string? cursor,
        CancellationToken cancellationToken);
}
