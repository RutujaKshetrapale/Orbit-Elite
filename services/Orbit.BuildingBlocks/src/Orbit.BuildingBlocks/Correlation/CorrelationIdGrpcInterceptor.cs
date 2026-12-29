using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.Extensions.Logging;
using Serilog.Context;

namespace Orbit.BuildingBlocks.Correlation;

public sealed class CorrelationIdClientInterceptor(ICorrelationIdAccessor accessor) : Interceptor
{
    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
        TRequest request,
        ClientInterceptorContext<TRequest, TResponse> context,
        AsyncUnaryCallContinuation<TRequest, TResponse> continuation)
    {
        Metadata headers = context.Options.Headers ?? new Metadata();
        Metadata.Entry? existing = headers.Get(CorrelationIdHeaders.MetadataKey);

        if (existing is null || !CorrelationIdHeaders.TryNormalize(existing.Value, out _))
        {
            for (int i = headers.Count - 1; i >= 0; i--)
            {
                if (string.Equals(headers[i].Key, CorrelationIdHeaders.MetadataKey, StringComparison.OrdinalIgnoreCase))
                {
                    headers.RemoveAt(i);
                }
            }

            headers.Add(
                CorrelationIdHeaders.MetadataKey,
                CorrelationIdHeaders.ResolveOrCreate(accessor.CorrelationId));
        }

        CallOptions newOptions = context.Options.WithHeaders(headers);
        ClientInterceptorContext<TRequest, TResponse> newContext = new(context.Method, context.Host, newOptions);
        return continuation(request, newContext);
    }
}

public sealed class CorrelationIdServerInterceptor(ILogger<CorrelationIdServerInterceptor> logger) : Interceptor
{
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        string? incoming = context.RequestHeaders.GetValue(CorrelationIdHeaders.MetadataKey);
        string correlationId = CorrelationIdHeaders.ResolveOrCreate(incoming);

        using (CorrelationIdAccessor.Push(correlationId))
        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            return await continuation(request, context);
        }
    }
}
