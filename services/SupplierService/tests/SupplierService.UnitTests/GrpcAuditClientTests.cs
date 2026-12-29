using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Orbit.BuildingBlocks.Contracts.Audit.V1;
using SupplierService.Application.Abstractions;
using SupplierService.Infrastructure.Grpc;
using Xunit;

namespace SupplierService.UnitTests;

public sealed class GrpcAuditClientTests
{
    private static AuditDispatchRequest CreateRequest() => new(
        EventId: "evt_grpc_1",
        CorrelationId: "corr-grpc-01",
        ActorType: "USER",
        ActorId: "local-analyst",
        ActorRole: "PROCUREMENT_ANALYST",
        SourceService: "SupplierService",
        Action: "SUPPLIER_CREATED",
        ResourceType: "SUPPLIER",
        ResourceId: "sup_1",
        PreviousState: null,
        NewState: "PROSPECT",
        PayloadJson: "{}",
        TimestampUtc: new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));

    private static AsyncUnaryCall<RecordAuditEventResponse> CreateUnaryCall(Task<RecordAuditEventResponse> responseTask)
        => new(
            responseTask,
            Task.FromResult(new Metadata()),
            () => Status.DefaultSuccess,
            () => new Metadata(),
            () => { });

    [Fact]
    public async Task RecordAuditEventAsync_ShouldReturnRecorded_WhenAccepted()
    {
        AuditGrpc.AuditGrpcClient grpcMock = Substitute.For<AuditGrpc.AuditGrpcClient>();
        grpcMock.RecordAuditEventAsync(
                Arg.Any<RecordAuditEventRequest>(),
                Arg.Any<Metadata>(),
                Arg.Any<DateTime?>(),
                Arg.Any<CancellationToken>())
            .Returns(CreateUnaryCall(Task.FromResult(new RecordAuditEventResponse
            {
                Accepted = true,
                EventId = "evt_grpc_1"
            })));

        GrpcAuditClient client = new(
            grpcMock,
            Options.Create(new AuditServiceOptions()),
            NullLogger<GrpcAuditClient>.Instance);

        AuditDispatchResult result = await client.RecordAuditEventAsync(CreateRequest(), CancellationToken.None);

        Assert.True(result.Recorded);
        Assert.Equal("evt_grpc_1", result.EventId);
        Assert.Equal(AuditFailureKind.None, result.FailureKind);
    }

    [Theory]
    [InlineData(StatusCode.InvalidArgument, AuditFailureKind.Permanent)]
    [InlineData(StatusCode.PermissionDenied, AuditFailureKind.Permanent)]
    [InlineData(StatusCode.FailedPrecondition, AuditFailureKind.Permanent)]
    [InlineData(StatusCode.Unimplemented, AuditFailureKind.Permanent)]
    [InlineData(StatusCode.Unavailable, AuditFailureKind.Transient)]
    [InlineData(StatusCode.DeadlineExceeded, AuditFailureKind.Transient)]
    [InlineData(StatusCode.ResourceExhausted, AuditFailureKind.Transient)]
    [InlineData(StatusCode.Internal, AuditFailureKind.Transient)]
    public async Task RecordAuditEventAsync_ShouldClassifyRpcExceptionsAccurately(
        StatusCode statusCode,
        AuditFailureKind expectedKind)
    {
        AuditGrpc.AuditGrpcClient grpcMock = Substitute.For<AuditGrpc.AuditGrpcClient>();
        grpcMock.RecordAuditEventAsync(
                Arg.Any<RecordAuditEventRequest>(),
                Arg.Any<Metadata>(),
                Arg.Any<DateTime?>(),
                Arg.Any<CancellationToken>())
            .Returns(CreateUnaryCall(Task.FromException<RecordAuditEventResponse>(
                new RpcException(new Status(statusCode, "simulated error")))));

        GrpcAuditClient client = new(
            grpcMock,
            Options.Create(new AuditServiceOptions()),
            NullLogger<GrpcAuditClient>.Instance);

        AuditDispatchResult result = await client.RecordAuditEventAsync(CreateRequest(), CancellationToken.None);

        Assert.False(result.Recorded);
        Assert.Equal(expectedKind, result.FailureKind);
        Assert.Contains(statusCode.ToString(), result.FailureReason);
    }

    [Fact]
    public async Task RecordAuditEventAsync_ShouldRethrowOperationCanceled_WhenCallerCancels()
    {
        using CancellationTokenSource cts = new();
        cts.Cancel();

        AuditGrpc.AuditGrpcClient grpcMock = Substitute.For<AuditGrpc.AuditGrpcClient>();
        grpcMock.RecordAuditEventAsync(
                Arg.Any<RecordAuditEventRequest>(),
                Arg.Any<Metadata>(),
                Arg.Any<DateTime?>(),
                Arg.Any<CancellationToken>())
            .Returns(CreateUnaryCall(Task.FromException<RecordAuditEventResponse>(
                new RpcException(new Status(StatusCode.Cancelled, "caller cancelled")))));

        GrpcAuditClient client = new(
            grpcMock,
            Options.Create(new AuditServiceOptions()),
            NullLogger<GrpcAuditClient>.Instance);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            client.RecordAuditEventAsync(CreateRequest(), cts.Token));
    }
}
