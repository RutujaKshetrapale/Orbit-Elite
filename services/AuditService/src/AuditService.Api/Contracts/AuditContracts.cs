using System.Text.Json.Serialization;
using AuditService.Domain.Entities;

namespace AuditService.Api.Contracts;

public sealed record AuditEventDto(
    [property: JsonPropertyName("event_id")] string EventId,
    [property: JsonPropertyName("correlation_id")] string CorrelationId,
    [property: JsonPropertyName("actor_type")] string ActorType,
    [property: JsonPropertyName("actor_id")] string ActorId,
    [property: JsonPropertyName("actor_role")] string? ActorRole,
    [property: JsonPropertyName("source_service")] string SourceService,
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("resource_type")] string ResourceType,
    [property: JsonPropertyName("resource_id")] string ResourceId,
    [property: JsonPropertyName("previous_state")] string? PreviousState,
    [property: JsonPropertyName("new_state")] string? NewState,
    [property: JsonPropertyName("payload_hash")] string PayloadHash,
    [property: JsonPropertyName("timestamp")] DateTimeOffset Timestamp)
{
    public static AuditEventDto FromDomain(AuditEvent e) => new(
        e.EventId,
        e.CorrelationId,
        e.ActorType.ToString(),
        e.ActorId,
        e.ActorRole,
        e.SourceService,
        e.Action,
        e.ResourceType,
        e.ResourceId,
        e.PreviousState,
        e.NewState,
        e.PayloadHash,
        e.TimestampUtc);
}

public sealed record RecordAuditEventHttpRequest(
    [property: JsonPropertyName("event_id")] string? EventId,
    [property: JsonPropertyName("actor_type")] string ActorType,
    [property: JsonPropertyName("actor_id")] string ActorId,
    [property: JsonPropertyName("actor_role")] string? ActorRole,
    [property: JsonPropertyName("source_service")] string SourceService,
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("resource_type")] string ResourceType,
    [property: JsonPropertyName("resource_id")] string ResourceId,
    [property: JsonPropertyName("previous_state")] string? PreviousState,
    [property: JsonPropertyName("new_state")] string? NewState,
    [property: JsonPropertyName("payload_json")] string? PayloadJson);

public sealed record PagedAuditResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<AuditEventDto> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor,
    [property: JsonPropertyName("limit")] int Limit);
