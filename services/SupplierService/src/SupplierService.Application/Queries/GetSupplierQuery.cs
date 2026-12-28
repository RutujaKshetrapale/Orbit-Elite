using Orbit.BuildingBlocks.Errors;
using SupplierService.Application.Abstractions;
using SupplierService.Domain.Entities;

namespace SupplierService.Application.Queries;

public sealed class GetSupplierHandler(ISupplierRepository repository)
{
    public async Task<Supplier> GetByIdAsync(string supplierId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(supplierId))
        {
            throw new OrbitBadRequestException("INVALID_SUPPLIER_ID", "supplier_id is required.");
        }

        Supplier? supplier = await repository.GetByIdAsync(supplierId.Trim(), cancellationToken);
        if (supplier is null)
        {
            throw new OrbitNotFoundException("SUPPLIER_NOT_FOUND", $"Supplier '{supplierId}' was not found.");
        }

        return supplier;
    }

    public Task<PagedSuppliersResult> ListAsync(
        string? status,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100)
        {
            throw new OrbitBadRequestException("INVALID_LIMIT", "limit must be between 1 and 100.");
        }

        string? normalizedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<SupplierStatus>(status.Trim(), ignoreCase: true, out SupplierStatus parsed))
            {
                throw new OrbitBadRequestException("INVALID_STATUS", $"Unsupported supplier status '{status}'.");
            }

            normalizedStatus = parsed.ToString();
        }

        return repository.ListAsync(normalizedStatus, limit, cursor, cancellationToken);
    }
}
