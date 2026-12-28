using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Serilog.Context;

namespace Orbit.BuildingBlocks.Correlation;

public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        string? incoming = context.Request.Headers[CorrelationIdHeaders.HeaderName].FirstOrDefault();
        string correlationId = CorrelationIdHeaders.ResolveOrCreate(incoming);

        context.TraceIdentifier = correlationId;
        context.Response.Headers[CorrelationIdHeaders.HeaderName] = correlationId;

        using (CorrelationIdAccessor.Push(correlationId))
        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }
}
