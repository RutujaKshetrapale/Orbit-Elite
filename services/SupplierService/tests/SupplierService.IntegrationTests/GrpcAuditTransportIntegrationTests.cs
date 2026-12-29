using AuditService.Application.Abstractions;
using AuditService.Domain.Entities;
using Grpc.Core;
using Orbit.BuildingBlocks.Correlation;
using SupplierService.Application.Abstractions;
using SupplierService.Infrastructure.Grpc;
using SupplierService.IntegrationTests.Support;
using Xunit;

namespace SupplierService.IntegrationTests;

[Trait("Category", "Grpc")]
public sealed class GrpcAuditTransportIntegrationTests
{
    private static AuditDispatchRequest BuildRequest(
        string eventId,
        string correlationId = "corr-grpc-int-01",
        string actorType = "USER",
        string action = "SUPPLIER_CREATED")
        => new(
            EventId: eventId,
            CorrelationId: correlationId,
            ActorType: actorType,
            ActorId: "local-analyst",
            ActorRole: "PROCUREMENT_ANALYST",
            SourceService: "SupplierService",
            Action: action,
            ResourceType: "supplier",
            ResourceId: $"sup_{eventId}",
            PreviousState: null,
            NewState: "PROSPECT",
            PayloadJson: $"{{\"event\":\"{eventId}\"}}",
            TimestampUtc: new DateTimeOffset(2026, 12, 29, 14, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task RecordAuditEventAsync_ShouldRoundTripProtobufPayloadAndPersistEventOverRealGrpc()
    {
        ScriptedAuditRepository repo = new();
        using InProcessAuditGrpcHost host = new(repo);
        using InProcessAuditGrpcHost.GrpcClientSession session = host.CreateGrpcAuditClient();

        AuditDispatchRequest request = BuildRequest("evt_grpc_roundtrip_1", "corr-grpc-roundtrip");
        AuditDispatchResult result = await session.Client.RecordAuditEventAsync(request, CancellationToken.None);

        Assert.True(result.Recorded);
        Assert.Equal("evt_grpc_roundtrip_1", result.EventId);
        Assert.Equal(AuditFailureKind.None, result.FailureKind);

        AuditEvent persisted = Assert.Single(repo.Events);
        Assert.Equal("evt_grpc_roundtrip_1", persisted.EventId);
        Assert.Equal("corr-grpc-roundtrip", persisted.CorrelationId);
        Assert.Equal(AuditActorType.USER, persisted.ActorType);
        Assert.Equal("local-analyst", persisted.ActorId);
        Assert.Equal("PROCUREMENT_ANALYST", persisted.ActorRole);
        Assert.Equal("SupplierService", persisted.SourceService);
        Assert.Equal("SUPPLIER_CREATED", persisted.Action);
        Assert.Equal("SUPPLIER", persisted.ResourceType);
        Assert.Equal("sup_evt_grpc_roundtrip_1", persisted.ResourceId);
        Assert.Equal("PROSPECT", persisted.NewState);
        Assert.Equal(request.TimestampUtc, persisted.TimestampUtc);
        Assert.Equal(AuditEvent.ComputeSha256Hex(request.PayloadJson), persisted.PayloadHash);
    }

    [Theory]
    [InlineData("", "corr-grpc-metadata-99")]
    [InlineData("   ", "corr-grpc-whitespace-01")]
    [InlineData("bad corr!", "corr-grpc-invalid-fallback")]
    public async Task RecordAuditEventAsync_ShouldInjectAccessorCorrelationId_WhenRequestCorrelationIdMissingOrInvalid(
        string requestCorrelationId,
        string expectedAccessorCorrelationId)
    {
        ScriptedAuditRepository repo = new();
        using InProcessAuditGrpcHost host = new(repo);
        CorrelationIdAccessor accessor = new();
        using InProcessAuditGrpcHost.GrpcClientSession session = host.CreateGrpcAuditClient(correlationAccessor: accessor);

        using IDisposable scope = CorrelationIdAccessor.Push(expectedAccessorCorrelationId);
        AuditDispatchRequest request = BuildRequest("evt_grpc_corr_1", correlationId: requestCorrelationId);

        AuditDispatchResult result = await session.Client.RecordAuditEventAsync(request, CancellationToken.None);

        Assert.True(result.Recorded);
        AuditEvent persisted = Assert.Single(repo.Events);
        Assert.Equal(expectedAccessorCorrelationId, persisted.CorrelationId);
    }

    [Fact]
    public async Task RecordAuditEventAsync_ShouldPreserveValidRequestCorrelationIdOverAccessorCorrelationId()
    {
        ScriptedAuditRepository repo = new();
        using InProcessAuditGrpcHost host = new(repo);
        CorrelationIdAccessor accessor = new();
        using InProcessAuditGrpcHost.GrpcClientSession session = host.CreateGrpcAuditClient(correlationAccessor: accessor);

        using IDisposable scope = CorrelationIdAccessor.Push("corr-accessor-secondary");
        AuditDispatchRequest request = BuildRequest("evt_grpc_corr_valid_1", correlationId: "corr-request-primary-01");

        AuditDispatchResult result = await session.Client.RecordAuditEventAsync(request, CancellationToken.None);

        Assert.True(result.Recorded);
        AuditEvent persisted = Assert.Single(repo.Events);
        Assert.Equal("corr-request-primary-01", persisted.CorrelationId);
    }

    [Fact]
    public async Task RecordAuditEventAsync_ShouldHandleDuplicateEventIdempotentlyOverRealGrpc()
    {
        ScriptedAuditRepository repo = new();
        using InProcessAuditGrpcHost host = new(repo);
        using InProcessAuditGrpcHost.GrpcClientSession session = host.CreateGrpcAuditClient();

        AuditDispatchRequest request = BuildRequest("evt_grpc_dup_1");

        AuditDispatchResult first = await session.Client.RecordAuditEventAsync(request, CancellationToken.None);
        AuditDispatchResult second = await session.Client.RecordAuditEventAsync(request, CancellationToken.None);

        Assert.True(first.Recorded);
        Assert.True(second.Recorded);
        Assert.Single(repo.Events);
    }

    [Fact]
    public async Task RecordAuditEventAsync_ShouldClassifyValidationErrorAsPermanentOverRealGrpc()
    {
        ScriptedAuditRepository repo = new();
        using InProcessAuditGrpcHost host = new(repo);
        using InProcessAuditGrpcHost.GrpcClientSession session = host.CreateGrpcAuditClient();

        AuditDispatchRequest invalid = BuildRequest("evt_grpc_invalid_1", actorType: "INVALID_ACTOR_TYPE");
        AuditDispatchResult result = await session.Client.RecordAuditEventAsync(invalid, CancellationToken.None);

        Assert.False(result.Recorded);
        Assert.Equal(AuditFailureKind.Permanent, result.FailureKind);
        Assert.Contains("InvalidArgument", result.FailureReason);
        Assert.Empty(repo.Events);
    }

    [Fact]
    public async Task RecordAuditEventAsync_ShouldClassifyUnavailableErrorAsTransientOverRealGrpc()
    {
        ScriptedAuditRepository repo = new()
        {
            OnAppend = (_, _) => throw new RpcException(new Status(StatusCode.Unavailable, "DynamoDB Local unreachable"))
        };

        using InProcessAuditGrpcHost host = new(repo);
        using InProcessAuditGrpcHost.GrpcClientSession session = host.CreateGrpcAuditClient();

        AuditDispatchResult result = await session.Client.RecordAuditEventAsync(
            BuildRequest("evt_grpc_unavail_1"),
            CancellationToken.None);

        Assert.False(result.Recorded);
        Assert.Equal(AuditFailureKind.Transient, result.FailureKind);
        Assert.Contains("Unavailable", result.FailureReason);
    }

    [Fact]
    public async Task RecordAuditEventAsync_ShouldClassifyDeadlineExceededAsTransient_WhenDeadlineExpiresOverRealGrpc()
    {
        ScriptedAuditRepository repo = new()
        {
            OnAppend = async (evt, ct) =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(1600), ct);
                return new AuditAppendResult(evt, AlreadyExisted: false);
            }
        };

        using InProcessAuditGrpcHost host = new(repo);
        using InProcessAuditGrpcHost.GrpcClientSession session = host.CreateGrpcAuditClient(
            new AuditServiceOptions { DeadlineSeconds = 1 });

        AuditDispatchResult timedOut = await session.Client.RecordAuditEventAsync(
            BuildRequest("evt_grpc_deadline_1"),
            CancellationToken.None);

        Assert.False(timedOut.Recorded);
        Assert.Equal(AuditFailureKind.Transient, timedOut.FailureKind);
        Assert.Contains("DeadlineExceeded", timedOut.FailureReason);
    }

    [Fact]
    public async Task RecordAuditEventAsync_ShouldThrowOperationCanceled_WhenCallerTokenAlreadyCancelled()
    {
        ScriptedAuditRepository repo = new();
        using InProcessAuditGrpcHost host = new(repo);
        using InProcessAuditGrpcHost.GrpcClientSession session = host.CreateGrpcAuditClient();

        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            session.Client.RecordAuditEventAsync(BuildRequest("evt_grpc_cancel_1"), cts.Token));
    }

    [Fact]
    public async Task RecordAuditEventAsync_ShouldThrowOperationCanceled_WhenCallerCancelsInFlight()
    {
        TaskCompletionSource handlerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedAuditRepository repo = new()
        {
            OnAppend = async (evt, ct) =>
            {
                handlerStarted.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return new AuditAppendResult(evt, AlreadyExisted: false);
            }
        };

        using InProcessAuditGrpcHost host = new(repo);
        using InProcessAuditGrpcHost.GrpcClientSession session = host.CreateGrpcAuditClient(
            new AuditServiceOptions { DeadlineSeconds = 10 });

        using CancellationTokenSource cts = new();
        Task<AuditDispatchResult> callTask = session.Client.RecordAuditEventAsync(
            BuildRequest("evt_grpc_cancel_inflight_1"),
            cts.Token);

        await handlerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => callTask);
    }
}
