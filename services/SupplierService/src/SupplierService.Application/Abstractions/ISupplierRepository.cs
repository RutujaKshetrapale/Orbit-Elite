using SupplierService.Domain.Entities;

namespace SupplierService.Application.Abstractions;

public sealed record CreateSupplierPersistenceResult(
    Supplier Supplier,
    bool CreatedFromIdempotency,
    string? AuditEventId = null);

public sealed record PagedSuppliersResult(
    IReadOnlyList<Supplier> Items,
    string? NextCursor,
    int Limit);

public interface ISupplierRepository
{
    Task<CreateSupplierPersistenceResult> CreateAsync(
        Supplier supplier,
        AuditOutboxItem outboxItem,
        string? idempotencyKey,
        string? requestHash,
        CancellationToken cancellationToken);

    Task<Supplier?> GetByIdAsync(string supplierId, CancellationToken cancellationToken);

    Task<PagedSuppliersResult> ListAsync(
        string? status,
        int limit,
        string? cursor,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AuditOutboxItem>> GetPendingAuditOutboxAsync(
        int maxItems,
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken);

    Task<AuditOutboxItem?> TryClaimAuditOutboxAsync(
        AuditOutboxItem item,
        string workerId,
        DateTimeOffset leaseUntilUtc,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    Task DeleteAuditOutboxAsync(
        AuditOutboxItem item,
        CancellationToken cancellationToken);

    Task RescheduleAuditOutboxAsync(
        AuditOutboxItem item,
        int newRetryCount,
        DateTimeOffset nextAttemptAtUtc,
        DateTimeOffset lastAttemptAtUtc,
        string lastError,
        CancellationToken cancellationToken);

    Task MoveToDeadLetterAsync(
        AuditOutboxItem item,
        int finalRetryCount,
        AuditOutboxFailureKind failureKind,
        DateTimeOffset failedAtUtc,
        string lastError,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AuditOutboxItem>> GetDeadLetterAuditOutboxAsync(
        int maxItems,
        CancellationToken cancellationToken);
}
