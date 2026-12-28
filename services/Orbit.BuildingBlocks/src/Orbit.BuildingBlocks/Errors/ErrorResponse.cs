using System.Text.Json.Serialization;

namespace Orbit.BuildingBlocks.Errors;

public sealed record ErrorDetail(
    [property: JsonPropertyName("field")] string Field,
    [property: JsonPropertyName("issue")] string Issue);

public sealed record ErrorBody(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("details")] IReadOnlyList<ErrorDetail>? Details = null);

public sealed record ErrorResponse(
    [property: JsonPropertyName("error")] ErrorBody Error,
    [property: JsonPropertyName("correlation_id")] string CorrelationId,
    [property: JsonPropertyName("timestamp")] DateTimeOffset Timestamp);
