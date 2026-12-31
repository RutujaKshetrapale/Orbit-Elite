using Amazon.DynamoDBv2.Model;
using AuditService.Application.Abstractions;
using AuditService.Infrastructure.Persistence;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SupplierService.Application.Abstractions;
using SupplierService.Application.Commands;
using SupplierService.Domain.Entities;
using SupplierService.Infrastructure.BackgroundServices;
using SupplierService.IntegrationTests.Support;
using Xunit;

namespace SupplierService.IntegrationTests;

[Trait("Category", "DynamoDbLocal")]
public sealed class OutboxEndToEndIntegrationTests
{
    private sealed class RealOutboxScopeFactory(
        ISupplierRepository supplierRepository,
        IAuditClient auditClient) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => new Scope(supplierRepository, auditClient);

        private sealed class Scope(ISupplierRepository supplierRepository, IAuditClient auditClient) : IServiceScope
        {
            public IServiceProvider ServiceProvider { get; } = new Provider(supplierRepository, auditClient);
            public void Dispose() { }
        }

        private sealed class Provider(ISupplierRepository supplierRepository, IAuditClient auditClient) : IServiceProvider
        {
            public object? GetService(Type serviceType)
            {
                if (serviceType == typeof(ISupplierRepository))
                {
                    return supplierRepository;
                }

                if (serviceType == typeof(IAuditClient))
                {
                    return auditClient;
                }

                return null;
            }
        }
    }

    private sealed class IsolatedAuditDynamoDbScope : IAsyncDisposable
    {
        public string TableName { get; } = $"orbit-test-aud-{Guid.NewGuid():N}";
        public DynamoDbAuditRepository Repository { get; }
        private readonly Amazon.DynamoDBv2.IAmazonDynamoDB _client;
        private readonly IOptions<Orbit.BuildingBlocks.DynamoDb.DynamoDbOptions> _options;

        public IsolatedAuditDynamoDbScope()
        {
            _options = Options.Create(new Orbit.BuildingBlocks.DynamoDb.DynamoDbOptions
            {
                ServiceUrl = DynamoDbTestEnvironment.GetServiceUrl(),
                Region = "ap-south-1",
                TableName = TableName,
                AutoCreateTable = true
            });

            _client = Orbit.BuildingBlocks.DynamoDb.DynamoDbClientFactory.Create(_options);
            Repository = new DynamoDbAuditRepository(_client, _options, NullLogger<DynamoDbAuditRepository>.Instance);
        }

        public async Task InitializeAsync()
        {
            AuditTableInitializer initializer = new(_client, _options, NullLogger<AuditTableInitializer>.Instance);
            await initializer.StartAsync(CancellationToken.None);
            await _client.DescribeTableAsync(TableName, CancellationToken.None);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _client.DeleteTableAsync(TableName, CancellationToken.None);
            }
            catch (ResourceNotFoundException)
            {
            }
            finally
            {
                _client.Dispose();
            }
        }
    }

    private static AuditOutboxRelayService BuildRelay(
        ISupplierRepository supplierRepository,
        IAuditClient auditClient,
        TimeProvider clock,
        AuditOutboxOptions? options = null)
        => new(
            new RealOutboxScopeFactory(supplierRepository, auditClient),
            Options.Create(options ?? new AuditOutboxOptions()),
            clock,
            NullLogger<AuditOutboxRelayService>.Instance);

    [Fact]
    public async Task EndToEndOutbox_ShouldDeliverPendingEventToAuditDynamoDbAndCleanUp()
    {
        await using IsolatedSupplierDynamoDbScope supScope = new();
        await using IsolatedAuditDynamoDbScope audScope = new();
        await supScope.InitializeAsync();
        await audScope.InitializeAsync();

        DateTimeOffset start = new(2026, 12, 29, 15, 0, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);

        using InProcessAuditGrpcHost auditHost = new(audScope.TableName);
        using InProcessAuditGrpcHost.GrpcClientSession grpcSession = auditHost.CreateGrpcAuditClient();

        Supplier supplier = Supplier.Create("E2E Delivery Corp", "US", null, null, RiskTier.LOW, start);
        AuditOutboxItem outbox = AuditOutboxItem.CreatePending(
            "evt_e2e_ok_1",
            "corr-e2e-ok-1",
            "USER",
            "local-analyst",
            "PROCUREMENT_ANALYST",
            "SupplierService",
            "SUPPLIER_CREATED",
            "SUPPLIER",
            supplier.SupplierId,
            null,
            "PROSPECT",
            "{\"ok\":true}",
            start,
            start);

        await supScope.Repository.CreateAsync(supplier, outbox, null, null, CancellationToken.None);

        AuditOutboxRelayService relay = BuildRelay(supScope.Repository, grpcSession.Client, clock);
        OutboxFlushSummary summary = await relay.FlushPendingAsync(CancellationToken.None);

        Assert.Equal(1, summary.DeliveredCount);
        Assert.Empty(await supScope.Repository.GetPendingAuditOutboxAsync(10, start.AddMinutes(1), CancellationToken.None));

        PagedAuditResult auditResult = await audScope.Repository.QueryByResourceAsync("SUPPLIER", supplier.SupplierId, 10, null, CancellationToken.None);
        AuditService.Domain.Entities.AuditEvent recorded = Assert.Single(auditResult.Items);
        Assert.Equal("evt_e2e_ok_1", recorded.EventId);
        Assert.Equal("corr-e2e-ok-1", recorded.CorrelationId);
    }

    [Fact]
    public async Task EndToEndOutbox_ShouldRetryTransientGrpcFailureAndPersistAfterRecovery()
    {
        await using IsolatedSupplierDynamoDbScope supScope = new();
        await using IsolatedAuditDynamoDbScope audScope = new();
        await supScope.InitializeAsync();
        await audScope.InitializeAsync();

        DateTimeOffset start = new(2026, 12, 29, 15, 10, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);

        int attempt = 0;
        ScriptedAuditRepository flakyAuditRepo = new()
        {
            OnAppend = async (evt, ct) =>
            {
                attempt++;
                if (attempt == 1)
                {
                    throw new RpcException(new Status(StatusCode.Unavailable, "Temporary outage"));
                }

                return await audScope.Repository.AppendAsync(evt, ct);
            }
        };

        using InProcessAuditGrpcHost auditHost = new(flakyAuditRepo);
        using InProcessAuditGrpcHost.GrpcClientSession grpcSession = auditHost.CreateGrpcAuditClient();

        Supplier supplier = Supplier.Create("Flaky Recovery Ltd", "GB", null, null, RiskTier.MEDIUM, start);
        AuditOutboxItem outbox = AuditOutboxItem.CreatePending(
            "evt_e2e_retry_1",
            "corr-e2e-retry-1",
            "USER",
            "local-analyst",
            "PROCUREMENT_ANALYST",
            "SupplierService",
            "SUPPLIER_CREATED",
            "SUPPLIER",
            supplier.SupplierId,
            null,
            "PROSPECT",
            "{}",
            start,
            start);

        await supScope.Repository.CreateAsync(supplier, outbox, null, null, CancellationToken.None);

        AuditOutboxRelayService relay = BuildRelay(
            supScope.Repository,
            grpcSession.Client,
            clock,
            new AuditOutboxOptions { BaseBackoffSeconds = 5, MaxRetryAttempts = 3 });

        // First flush fails transiently -> RetryCount=1, NextAttemptAtUtc=+5s
        OutboxFlushSummary first = await relay.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(1, first.RescheduledCount);
        Assert.Empty(await supScope.Repository.GetPendingAuditOutboxAsync(10, start.AddSeconds(2), CancellationToken.None));

        // Advance past backoff -> second flush succeeds and writes to real AuditService DynamoDB table
        clock.Advance(TimeSpan.FromSeconds(5));
        OutboxFlushSummary second = await relay.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(1, second.DeliveredCount);
        Assert.Empty(await supScope.Repository.GetPendingAuditOutboxAsync(10, start.AddMinutes(1), CancellationToken.None));

        PagedAuditResult stored = await audScope.Repository.QueryByResourceAsync("SUPPLIER", supplier.SupplierId, 10, null, CancellationToken.None);
        Assert.Single(stored.Items);
    }

    [Fact]
    public async Task EndToEndOutbox_ShouldMovePermanentGrpcFailureToDeadLetterPartition()
    {
        await using IsolatedSupplierDynamoDbScope supScope = new();
        await using IsolatedAuditDynamoDbScope audScope = new();
        await supScope.InitializeAsync();
        await audScope.InitializeAsync();

        DateTimeOffset start = new(2026, 12, 29, 15, 20, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);

        using InProcessAuditGrpcHost auditHost = new(audScope.TableName);
        using InProcessAuditGrpcHost.GrpcClientSession grpcSession = auditHost.CreateGrpcAuditClient();

        Supplier supplier = Supplier.Create("Bad Actor Type Co", "US", null, null, RiskTier.LOW, start);
        AuditOutboxItem invalidOutbox = AuditOutboxItem.CreatePending(
            "evt_e2e_perm_1",
            "corr-e2e-perm-1",
            "INVALID_ACTOR_TYPE",
            "local-analyst",
            null,
            "SupplierService",
            "SUPPLIER_CREATED",
            "SUPPLIER",
            supplier.SupplierId,
            null,
            "PROSPECT",
            "{}",
            start,
            start);

        await supScope.Repository.CreateAsync(supplier, invalidOutbox, null, null, CancellationToken.None);

        AuditOutboxRelayService relay = BuildRelay(supScope.Repository, grpcSession.Client, clock);
        OutboxFlushSummary summary = await relay.FlushPendingAsync(CancellationToken.None);

        Assert.Equal(1, summary.DeadLetteredCount);
        Assert.Empty(await supScope.Repository.GetPendingAuditOutboxAsync(10, start.AddMinutes(5), CancellationToken.None));

        IReadOnlyList<AuditOutboxItem> dlq = await supScope.Repository.GetDeadLetterAuditOutboxAsync(10, CancellationToken.None);
        AuditOutboxItem dead = Assert.Single(dlq);
        Assert.Equal("evt_e2e_perm_1", dead.EventId);
        Assert.Equal(AuditOutboxStatus.DEAD_LETTER, dead.Status);
        Assert.Equal(AuditOutboxFailureKind.PERMANENT, dead.FailureKind);

        PagedAuditResult auditResult = await audScope.Repository.QueryByResourceAsync("SUPPLIER", supplier.SupplierId, 10, null, CancellationToken.None);
        Assert.Empty(auditResult.Items);
    }

    [Fact]
    public async Task EndToEndOutbox_ShouldRecoverInterruptedCreationExpiredLeaseAndDuplicateDeliveryWithoutDuplicates()
    {
        await using IsolatedSupplierDynamoDbScope supScope = new();
        await using IsolatedAuditDynamoDbScope audScope = new();
        await supScope.InitializeAsync();
        await audScope.InitializeAsync();

        DateTimeOffset start = new(2026, 12, 29, 15, 30, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);

        using InProcessAuditGrpcHost auditHost = new(audScope.TableName);
        using InProcessAuditGrpcHost.GrpcClientSession grpcSession = auditHost.CreateGrpcAuditClient();

        // Simulate CreateSupplierHandler persisting Supplier + Outbox atomically with 5s grace,
        // then crashing before synchronous gRPC runs.
        Supplier supplier = Supplier.Create("Crash Recovery Inc", "FR", null, null, RiskTier.LOW, start);
        AuditOutboxItem outbox = AuditOutboxItem.CreatePending(
            "evt_e2e_recover_1",
            "corr-e2e-recover-1",
            "USER",
            "local-analyst",
            "PROCUREMENT_ANALYST",
            "SupplierService",
            "SUPPLIER_CREATED",
            "SUPPLIER",
            supplier.SupplierId,
            null,
            "PROSPECT",
            "{}",
            start,
            start.AddSeconds(5));

        await supScope.Repository.CreateAsync(
            supplier,
            outbox,
            "idemp-crash-01",
            CreateSupplierRequestHasher.ComputeHash(supplier),
            CancellationToken.None);

        // Simulate worker-1 claiming the outbox item after grace period and crashing before completing
        clock.Advance(TimeSpan.FromSeconds(5));
        IReadOnlyList<AuditOutboxItem> pending = await supScope.Repository.GetPendingAuditOutboxAsync(10, clock.GetUtcNow(), CancellationToken.None);
        AuditOutboxItem claimedByDeadWorker = (await supScope.Repository.TryClaimAuditOutboxAsync(
            Assert.Single(pending),
            "crashed-worker",
            clock.GetUtcNow().AddSeconds(30),
            clock.GetUtcNow(),
            CancellationToken.None))!;

        // Simulate duplicate delivery: even if the audit event was already delivered before crash,
        // reclaiming after lease expiry and delivering again produces only 1 audit record.
        await grpcSession.Client.RecordAuditEventAsync(
            new AuditDispatchRequest(
                claimedByDeadWorker.EventId,
                claimedByDeadWorker.CorrelationId,
                claimedByDeadWorker.ActorType,
                claimedByDeadWorker.ActorId,
                claimedByDeadWorker.ActorRole,
                claimedByDeadWorker.SourceService,
                claimedByDeadWorker.Action,
                claimedByDeadWorker.ResourceType,
                claimedByDeadWorker.ResourceId,
                claimedByDeadWorker.PreviousState,
                claimedByDeadWorker.NewState,
                claimedByDeadWorker.PayloadJson,
                claimedByDeadWorker.CreatedAtUtc),
            CancellationToken.None);

        clock.Advance(TimeSpan.FromSeconds(31));
        AuditOutboxRelayService recoveredRelay = BuildRelay(supScope.Repository, grpcSession.Client, clock);
        OutboxFlushSummary summary = await recoveredRelay.FlushPendingAsync(CancellationToken.None);

        Assert.Equal(1, summary.DeliveredCount);
        Assert.Empty(await supScope.Repository.GetPendingAuditOutboxAsync(10, clock.GetUtcNow().AddMinutes(1), CancellationToken.None));

        PagedAuditResult stored = await audScope.Repository.QueryByResourceAsync("SUPPLIER", supplier.SupplierId, 10, null, CancellationToken.None);
        AuditService.Domain.Entities.AuditEvent onlyEvent = Assert.Single(stored.Items);
        Assert.Equal("evt_e2e_recover_1", onlyEvent.EventId);
    }

    [Fact]
    public async Task EndToEndOutbox_ShouldEnsureConcurrentWorkersDeliverEachPendingEventOnce()
    {
        await using IsolatedSupplierDynamoDbScope supScope = new();
        await using IsolatedAuditDynamoDbScope audScope = new();
        await supScope.InitializeAsync();
        await audScope.InitializeAsync();

        DateTimeOffset start = new(2026, 12, 29, 15, 45, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start.AddSeconds(1));

        using InProcessAuditGrpcHost auditHost = new(audScope.TableName);
        using InProcessAuditGrpcHost.GrpcClientSession grpcSession = auditHost.CreateGrpcAuditClient();

        List<string> supplierIds = [];
        for (int i = 1; i <= 4; i++)
        {
            DateTimeOffset ts = start.AddMilliseconds(i);
            Supplier supplier = Supplier.Create($"Concurrent Co {i}", "NL", null, null, RiskTier.MEDIUM, ts);
            supplierIds.Add(supplier.SupplierId);
            await supScope.Repository.CreateAsync(
                supplier,
                AuditOutboxItem.CreatePending(
                    $"evt_e2e_conc_{i}",
                    $"corr-e2e-conc-{i}",
                    "USER",
                    "local-analyst",
                    "PROCUREMENT_ANALYST",
                    "SupplierService",
                    "SUPPLIER_CREATED",
                    "SUPPLIER",
                    supplier.SupplierId,
                    null,
                    "PROSPECT",
                    "{}",
                    ts,
                    ts),
                null,
                null,
                CancellationToken.None);
        }

        IReadOnlyList<AuditOutboxItem> initialPending = await supScope.Repository.GetPendingAuditOutboxAsync(10, clock.GetUtcNow(), CancellationToken.None);
        Assert.Equal(4, initialPending.Count);

        AuditOutboxRelayService worker1 = BuildRelay(supScope.Repository, grpcSession.Client, clock, new AuditOutboxOptions { BatchSize = 10 });
        AuditOutboxRelayService worker2 = BuildRelay(supScope.Repository, grpcSession.Client, clock, new AuditOutboxOptions { BatchSize = 10 });

        OutboxFlushSummary[] results = await Task.WhenAll(
            worker1.FlushPendingAsync(CancellationToken.None),
            worker2.FlushPendingAsync(CancellationToken.None));

        Assert.Equal(4, results.Sum(r => r.DeliveredCount));
        Assert.Empty(await supScope.Repository.GetPendingAuditOutboxAsync(10, start.AddMinutes(1), CancellationToken.None));

        foreach (string supplierId in supplierIds)
        {
            PagedAuditResult events = await audScope.Repository.QueryByResourceAsync("SUPPLIER", supplierId, 10, null, CancellationToken.None);
            Assert.Single(events.Items);
        }
    }
}
