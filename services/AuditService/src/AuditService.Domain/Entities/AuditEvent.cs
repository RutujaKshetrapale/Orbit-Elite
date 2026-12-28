using System.Security.Cryptography;
using System.Text;

namespace AuditService.Domain.Entities;

public enum AuditActorType
{
    USER,
    SYSTEM,
    AGENT,
    POLICY_ENGINE,
    EVENT_INTEGRATION
}

public sealed class AuditEvent
{
    private AuditEvent(
        string eventId,
        string correlationId,
        AuditActorType actorType,
        string actorId,
        string? actorRole,
        string sourceService,
        string action,
        string resourceType,
        string resourceId,
        string? previousState,
        string? newState,
        string payloadHash,
        DateTimeOffset timestampUtc)
    {
        EventId = eventId;
        CorrelationId = correlationId;
        ActorType = actorType;
        ActorId = actorId;
        ActorRole = actorRole;
        SourceService = sourceService;
        Action = action;
        ResourceType = resourceType;
        ResourceId = resourceId;
        PreviousState = previousState;
        NewState = newState;
        PayloadHash = payloadHash;
        TimestampUtc = timestampUtc;
    }

    public string EventId { get; }
    public string CorrelationId { get; }
    public AuditActorType ActorType { get; }
    public string ActorId { get; }
    public string? ActorRole { get; }
    public string SourceService { get; }
    public string Action { get; }
    public string ResourceType { get; }
    public string ResourceId { get; }
    public string? PreviousState { get; }
    public string? NewState { get; }
    public string PayloadHash { get; }
    public DateTimeOffset TimestampUtc { get; }

    public static AuditEvent Create(
        string? eventId,
        string correlationId,
        AuditActorType actorType,
        string actorId,
        string? actorRole,
        string sourceService,
        string action,
        string resourceType,
        string resourceId,
        string? previousState,
        string? newState,
        string? payloadJson,
        DateTimeOffset? timestampUtc = null)
    {
        string resolvedEventId = string.IsNullOrWhiteSpace(eventId)
            ? Guid.NewGuid().ToString("N")
            : eventId.Trim();

        DateTimeOffset resolvedTimestamp = (timestampUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        string canonicalPayload = string.IsNullOrEmpty(payloadJson)
            ? $"{sourceService}|{action}|{resourceType}|{resourceId}|{previousState}|{newState}|{resolvedTimestamp:O}"
            : payloadJson;

        string payloadHash = ComputeSha256Hex(canonicalPayload);

        return new AuditEvent(
            resolvedEventId,
            correlationId.Trim(),
            actorType,
            actorId.Trim(),
            string.IsNullOrWhiteSpace(actorRole) ? null : actorRole.Trim(),
            sourceService.Trim(),
            action.Trim(),
            resourceType.Trim().ToUpperInvariant(),
            resourceId.Trim(),
            string.IsNullOrWhiteSpace(previousState) ? null : previousState.Trim(),
            string.IsNullOrWhiteSpace(newState) ? null : newState.Trim(),
            payloadHash,
            resolvedTimestamp);
    }

    public static AuditEvent Rehydrate(
        string eventId,
        string correlationId,
        AuditActorType actorType,
        string actorId,
        string? actorRole,
        string sourceService,
        string action,
        string resourceType,
        string resourceId,
        string? previousState,
        string? newState,
        string payloadHash,
        DateTimeOffset timestampUtc)
        => new(
            eventId,
            correlationId,
            actorType,
            actorId,
            actorRole,
            sourceService,
            action,
            resourceType,
            resourceId,
            previousState,
            newState,
            payloadHash,
            timestampUtc);

    public static string ComputeSha256Hex(string input)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(bytes);
    }
}
