using System.Globalization;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using Orbit.BuildingBlocks.Contracts.Audit.V1;
using Orbit.BuildingBlocks.Correlation;
using SupplierService.Application.Abstractions;

namespace SupplierService.Infrastructure.Grpc;

public sealed class AuditServiceOptions
{
    public const string SectionName = "AuditService";
    public string GrpcEndpoint { get; set; } = "http://localhost:5102";
    public int DeadlineSeconds { get; set; } = 3;
}

public sealed class GrpcAuditClient(
    AuditGrpc.AuditGrpcClient client,
    Microsoft.Extensions.Options.IOptions<AuditServiceOptions> optionsAccessor,
    ILogger<GrpcAuditClient> logger) : IAuditClient
{
    public async Task<AuditDispatchResult> RecordAuditEventAsync(
        AuditDispatchRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(Math.Max(1, optionsAccessor.Value.DeadlineSeconds));
            Metadata headers = new();
            string resolvedBodyCorrelationId = string.Empty;

            if (CorrelationIdHeaders.TryNormalize(request.CorrelationId, out string? normalizedCorrelationId))
            {
                headers.Add(CorrelationIdHeaders.MetadataKey, normalizedCorrelationId);
                resolvedBodyCorrelationId = normalizedCorrelationId;
            }

            RecordAuditEventResponse response = await client.RecordAuditEventAsync(
                new RecordAuditEventRequest
                {
                    EventId = request.EventId,
                    CorrelationId = resolvedBodyCorrelationId,
                    ActorType = request.ActorType,
                    ActorId = request.ActorId,
                    ActorRole = request.ActorRole ?? string.Empty,
                    SourceService = request.SourceService,
                    Action = request.Action,
                    ResourceType = request.ResourceType,
                    ResourceId = request.ResourceId,
                    PreviousState = request.PreviousState ?? string.Empty,
                    NewState = request.NewState ?? string.Empty,
                    PayloadJson = request.PayloadJson,
                    TimestampUtc = request.TimestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                },
                headers: headers,
                deadline: deadline,
                cancellationToken: cancellationToken);

            if (response.Accepted)
            {
                return new AuditDispatchResult(true, response.EventId);
            }

            return new AuditDispatchResult(
                false,
                request.EventId,
                "AuditService did not accept event.",
                AuditFailureKind.Transient);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (RpcException ex) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("AuditService gRPC call cancelled by caller.", ex, cancellationToken);
        }
        catch (RpcException ex)
        {
            AuditFailureKind failureKind = ClassifyStatusCode(ex.StatusCode);
            logger.LogWarning(
                ex,
                "AuditService gRPC call failed with status {StatusCode} ({FailureKind}) for EventId {EventId}",
                ex.StatusCode,
                failureKind,
                request.EventId);

            return new AuditDispatchResult(false, request.EventId, $"{ex.StatusCode}: {ex.Status.Detail}", failureKind);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Unexpected transient error calling AuditService gRPC for EventId {EventId}",
                request.EventId);

            return new AuditDispatchResult(false, request.EventId, ex.GetType().Name, AuditFailureKind.Transient);
        }
    }

    public static AuditFailureKind ClassifyStatusCode(StatusCode statusCode) => statusCode switch
    {
        StatusCode.InvalidArgument
            or StatusCode.FailedPrecondition
            or StatusCode.OutOfRange
            or StatusCode.PermissionDenied
            or StatusCode.Unauthenticated
            or StatusCode.Unimplemented
            or StatusCode.NotFound
            or StatusCode.AlreadyExists => AuditFailureKind.Permanent,
        _ => AuditFailureKind.Transient
    };
}
