using SupplierService.Domain.Entities;

namespace SupplierService.Application.Abstractions;

public sealed record CreateSupplierPersistenceResult(
    Supplier Supplier,
    bool CreatedFromIdempotency);

public sealed record PagedSuppliersResult(
    IReadOnlyList<Supplier> Items,
    string? NextCursor,
    int Limit);

public interface ISupplierRepository
{
    Task<CreateSupplierPersistenceResult> CreateAsync(
        Supplier supplier,
        string? idempotencyKey,
        CancellationToken cancellationToken);

    Task<Supplier?> GetByIdAsync(string supplierId, CancellationToken cancellationToken);

    Task<PagedSuppliersResult> ListAsync(
        string? status,
        int limit,
        string? cursor,
        CancellationToken cancellationToken);

    Task EnqueueAuditOutboxAsync(AuditOutboxItem item, CancellationToken cancellationToken);

    Task<IReadOnlyList<AuditOutboxItem>> GetPendingAuditOutboxAsync(
        int maxItems,
        CancellationToken cancellationToken);

    Task DeleteAuditOutboxAsync(string outboxSk, CancellationToken cancellationToken);
}
