namespace SupplierService.Application.Abstractions;

public enum AuditFailureKind
{
    None = 0,
    Transient = 1,
    Permanent = 2
}

public sealed record AuditDispatchRequest(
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
    DateTimeOffset TimestampUtc);

public sealed record AuditDispatchResult(
    bool Recorded,
    string EventId,
    string? FailureReason = null,
    AuditFailureKind FailureKind = AuditFailureKind.None);

public interface IAuditClient
{
    Task<AuditDispatchResult> RecordAuditEventAsync(
        AuditDispatchRequest request,
        CancellationToken cancellationToken);
}
