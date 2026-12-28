using AuditService.Application.Abstractions;
using Orbit.BuildingBlocks.Errors;

namespace AuditService.Application.Queries;

public sealed class GetAuditEventsHandler(IAuditRepository repository)
{
    public Task<PagedAuditResult> GetByCaseAsync(
        string caseId,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        int normalizedLimit = NormalizeLimit(limit);
        return repository.QueryByResourceAsync("CASE", caseId, normalizedLimit, cursor, cancellationToken);
    }

    public Task<PagedAuditResult> GetAsync(
        string? resourceType,
        string? resourceId,
        string? date,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        int normalizedLimit = NormalizeLimit(limit);

        if (!string.IsNullOrWhiteSpace(resourceType) || !string.IsNullOrWhiteSpace(resourceId))
        {
            if (string.IsNullOrWhiteSpace(resourceType) || string.IsNullOrWhiteSpace(resourceId))
            {
                throw new OrbitBadRequestException(
                    "INVALID_AUDIT_FILTER",
                    "Both resource_type and resource_id must be provided together.");
            }

            return repository.QueryByResourceAsync(
                resourceType.Trim().ToUpperInvariant(),
                resourceId.Trim(),
                normalizedLimit,
                cursor,
                cancellationToken);
        }

        string dateBucket = string.IsNullOrWhiteSpace(date)
            ? DateTimeOffset.UtcNow.ToString("yyyy-MM-dd")
            : date.Trim();

        return repository.QueryByDateBucketAsync(dateBucket, normalizedLimit, cursor, cancellationToken);
    }

    private static int NormalizeLimit(int limit)
    {
        if (limit is < 1 or > 100)
        {
            throw new OrbitBadRequestException("INVALID_LIMIT", "limit must be between 1 and 100.");
        }

        return limit;
    }
}
