using System.Globalization;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using Orbit.BuildingBlocks.Contracts.Audit.V1;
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
            Metadata headers = new()
            {
                { Orbit.BuildingBlocks.Correlation.CorrelationIdHeaders.MetadataKey, request.CorrelationId }
            };

            RecordAuditEventResponse response = await client.RecordAuditEventAsync(
                new RecordAuditEventRequest
                {
                    EventId = request.EventId,
                    CorrelationId = request.CorrelationId,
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
                    TimestampUtc = request.TimestampUtc.ToString("O", CultureInfo.InvariantCulture)
                },
                headers: headers,
                deadline: deadline,
                cancellationToken: cancellationToken);

            return new AuditDispatchResult(response.Accepted, response.EventId);
        }
        catch (RpcException ex)
        {
            logger.LogWarning(
                ex,
                "AuditService gRPC call failed with status {StatusCode} for EventId {EventId}",
                ex.StatusCode,
                request.EventId);

            return new AuditDispatchResult(false, request.EventId, ex.StatusCode.ToString());
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Unexpected error calling AuditService gRPC for EventId {EventId}",
                request.EventId);

            return new AuditDispatchResult(false, request.EventId, ex.GetType().Name);
        }
    }
}
