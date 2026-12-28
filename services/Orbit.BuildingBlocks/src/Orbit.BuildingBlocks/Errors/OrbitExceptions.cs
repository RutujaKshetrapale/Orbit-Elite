using System.Net;

namespace Orbit.BuildingBlocks.Errors;

public abstract class OrbitException(
    string code,
    string message,
    HttpStatusCode statusCode,
    IReadOnlyList<ErrorDetail>? details = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public HttpStatusCode StatusCode { get; } = statusCode;
    public IReadOnlyList<ErrorDetail>? Details { get; } = details;
}

public sealed class OrbitValidationException(
    string message,
    IReadOnlyList<ErrorDetail>? details = null)
    : OrbitException("VALIDATION_ERROR", message, HttpStatusCode.UnprocessableEntity, details);

public sealed class OrbitBadRequestException(
    string code,
    string message,
    IReadOnlyList<ErrorDetail>? details = null)
    : OrbitException(code, message, HttpStatusCode.BadRequest, details);

public sealed class OrbitNotFoundException(
    string code,
    string message)
    : OrbitException(code, message, HttpStatusCode.NotFound);

public sealed class OrbitConflictException(
    string code,
    string message,
    IReadOnlyList<ErrorDetail>? details = null)
    : OrbitException(code, message, HttpStatusCode.Conflict, details);

public sealed class OrbitDependencyUnavailableException(
    string code,
    string message,
    Exception? innerException = null)
    : OrbitException(code, message, HttpStatusCode.ServiceUnavailable, null, innerException);
