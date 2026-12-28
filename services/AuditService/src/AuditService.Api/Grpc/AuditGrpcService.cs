using System.Globalization;
using AuditService.Application.Abstractions;
using AuditService.Application.Commands;
using Grpc.Core;
using Orbit.BuildingBlocks.Contracts.Audit.V1;
using Orbit.BuildingBlocks.Correlation;
using Orbit.BuildingBlocks.Errors;

namespace AuditService.Api.Grpc;

public sealed class AuditGrpcService(
    RecordAuditEventHandler handler,
    ICorrelationIdAccessor correlationIdAccessor) : AuditGrpc.AuditGrpcBase
{
    public override async Task<RecordAuditEventResponse> RecordAuditEvent(
        RecordAuditEventRequest request,
        ServerCallContext context)
    {
        string correlationId = string.IsNullOrWhiteSpace(request.CorrelationId)
            ? correlationIdAccessor.CorrelationId
            : request.CorrelationId;

        DateTimeOffset? timestampUtc = null;
        if (!string.IsNullOrWhiteSpace(request.TimestampUtc)
            && DateTimeOffset.TryParse(request.TimestampUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed))
        {
            timestampUtc = parsed;
        }

        try
        {
            AuditAppendResult result = await handler.HandleAsync(
                new RecordAuditEventCommand(
                    request.EventId,
                    correlationId,
                    request.ActorType,
                    request.ActorId,
                    request.ActorRole,
                    request.SourceService,
                    request.Action,
                    request.ResourceType,
                    request.ResourceId,
                    request.PreviousState,
                    request.NewState,
                    request.PayloadJson,
                    timestampUtc),
                context.CancellationToken);

            return new RecordAuditEventResponse
            {
                Accepted = true,
                EventId = result.Event.EventId,
                PayloadHash = result.Event.PayloadHash,
                RecordedAtUtc = result.Event.TimestampUtc.ToString("O", CultureInfo.InvariantCulture)
            };
        }
        catch (OrbitValidationException ex)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, ex.Message));
        }
    }
}
