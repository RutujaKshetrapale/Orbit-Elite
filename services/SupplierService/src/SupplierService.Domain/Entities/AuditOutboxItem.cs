namespace SupplierService.Domain.Entities;

public enum AuditOutboxStatus
{
    PENDING,
    IN_FLIGHT,
    DEAD_LETTER
}

public enum AuditOutboxFailureKind
{
    NONE,
    TRANSIENT,
    PERMANENT,
    RETRIES_EXHAUSTED
}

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
    int RetryCount,
    AuditOutboxStatus Status = AuditOutboxStatus.PENDING,
    int Version = 1,
    DateTimeOffset? NextAttemptAtUtc = null,
    DateTimeOffset? LastAttemptAtUtc = null,
    DateTimeOffset? DeadLetteredAtUtc = null,
    string? LastError = null,
    string? LeaseOwner = null,
    DateTimeOffset? LeaseUntilUtc = null,
    AuditOutboxFailureKind FailureKind = AuditOutboxFailureKind.NONE)
{
    public static AuditOutboxItem CreatePending(
        string eventId,
        string correlationId,
        string actorType,
        string actorId,
        string? actorRole,
        string sourceService,
        string action,
        string resourceType,
        string resourceId,
        string? previousState,
        string? newState,
        string payloadJson,
        DateTimeOffset createdAtUtc,
        DateTimeOffset nextAttemptAtUtc)
    {
        DateTimeOffset createdUtc = createdAtUtc.ToUniversalTime();
        DateTimeOffset nextUtc = nextAttemptAtUtc.ToUniversalTime();

        return new AuditOutboxItem(
            OutboxSk: $"{createdUtc:O}#{eventId}",
            EventId: eventId,
            CorrelationId: correlationId,
            ActorType: actorType,
            ActorId: actorId,
            ActorRole: actorRole,
            SourceService: sourceService,
            Action: action,
            ResourceType: resourceType,
            ResourceId: resourceId,
            PreviousState: previousState,
            NewState: newState,
            PayloadJson: payloadJson,
            CreatedAtUtc: createdUtc,
            RetryCount: 0,
            Status: AuditOutboxStatus.PENDING,
            Version: 1,
            NextAttemptAtUtc: nextUtc);
    }
}
