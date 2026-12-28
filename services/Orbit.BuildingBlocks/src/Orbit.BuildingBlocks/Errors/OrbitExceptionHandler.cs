using System.Net;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Orbit.BuildingBlocks.Correlation;

namespace Orbit.BuildingBlocks.Errors;

public sealed class OrbitExceptionHandler(
    ICorrelationIdAccessor correlationIdAccessor,
    ILogger<OrbitExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        string correlationId = correlationIdAccessor.CorrelationId;

        (HttpStatusCode statusCode, string code, string message, IReadOnlyList<ErrorDetail>? details) = exception switch
        {
            OrbitException orbitEx => (orbitEx.StatusCode, orbitEx.Code, orbitEx.Message, orbitEx.Details),
            BadHttpRequestException => (HttpStatusCode.BadRequest, "INVALID_REQUEST", "The HTTP request payload is malformed.", null),
            _ => (HttpStatusCode.InternalServerError, "INTERNAL_SERVER_ERROR", "An unexpected internal error occurred.", null)
        };

        if ((int)statusCode >= 500)
        {
            logger.LogError(exception, "Unhandled server error {ErrorCode} for request {Path}", code, httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning("Handled domain error {ErrorCode} ({StatusCode}) for request {Path}: {Message}", code, (int)statusCode, httpContext.Request.Path, message);
        }

        httpContext.Response.StatusCode = (int)statusCode;
        httpContext.Response.Headers[CorrelationIdHeaders.HeaderName] = correlationId;

        ErrorResponse payload = new(
            new ErrorBody(code, message, details),
            correlationId,
            DateTimeOffset.UtcNow);

        await httpContext.Response.WriteAsJsonAsync(payload, cancellationToken);
        return true;
    }
}
