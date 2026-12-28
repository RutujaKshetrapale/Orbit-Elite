namespace SupplierService.Domain.Entities;

public sealed record AuditOutboxItem(
    string OutboxSk,
    string EventId,
    string CorrelationId,
    string ActorType,
    string ActorId,
    string? ActorRole,
    string SourceService,
    string Action,
    string ResourceType,
    string ResourceId,
    string? PreviousState,
    string? NewState,
    string PayloadJson,
    DateTimeOffset CreatedAtUtc,
    int RetryCount);
