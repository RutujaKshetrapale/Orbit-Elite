using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SupplierService.Application.Abstractions;
using SupplierService.Application.Commands;
using SupplierService.Domain.Entities;
using SupplierService.Infrastructure.BackgroundServices;
using SupplierService.UnitTests.TestDoubles;
using Xunit;

namespace SupplierService.UnitTests;

public sealed class AuditOutboxRelayServiceTests
{
    private sealed class ThreadSafeInMemoryOutboxRepository : ISupplierRepository
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, AuditOutboxItem> _active = new(StringComparer.Ordinal);
        private readonly Dictionary<string, AuditOutboxItem> _dlq = new(StringComparer.Ordinal);

        public bool FailNextDeleteOnce { get; set; }

        public void SeedPending(AuditOutboxItem item)
        {
            lock (_gate)
            {
                _active[item.OutboxSk] = item;
            }
        }

        public AuditOutboxItem? GetActive(string outboxSk)
        {
            lock (_gate)
            {
                return _active.TryGetValue(outboxSk, out AuditOutboxItem? item) ? item : null;
            }
        }

        public int ActiveCount
        {
            get
            {
                lock (_gate)
                {
                    return _active.Count;
                }
            }
        }

        public Task<CreateSupplierPersistenceResult> CreateAsync(
            Supplier supplier,
            AuditOutboxItem outboxItem,
            string? idempotencyKey,
            string? requestHash,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<Supplier?> GetByIdAsync(string supplierId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PagedSuppliersResult> ListAsync(string? status, int limit, string? cursor, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<AuditOutboxItem>> GetPendingAuditOutboxAsync(
            int maxItems,
            DateTimeOffset asOfUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                DateTimeOffset now = asOfUtc.ToUniversalTime();
                List<AuditOutboxItem> items = _active.Values
                    .Where(item =>
                        (item.NextAttemptAtUtc is null || item.NextAttemptAtUtc.Value <= now) &&
                        (item.LeaseUntilUtc is null || item.LeaseUntilUtc.Value <= now))
                    .OrderBy(item => item.CreatedAtUtc)
                    .ThenBy(item => item.OutboxSk, StringComparer.Ordinal)
                    .Take(maxItems)
                    .ToList();

                return Task.FromResult<IReadOnlyList<AuditOutboxItem>>(items);
            }
        }

        public Task<AuditOutboxItem?> TryClaimAuditOutboxAsync(
            AuditOutboxItem item,
            string workerId,
            DateTimeOffset leaseUntilUtc,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_active.TryGetValue(item.OutboxSk, out AuditOutboxItem? current))
                {
                    return Task.FromResult<AuditOutboxItem?>(null);
                }

                if (current.Version != item.Version)
                {
                    return Task.FromResult<AuditOutboxItem?>(null);
                }

                if (current.LeaseUntilUtc is not null && current.LeaseUntilUtc.Value > nowUtc.ToUniversalTime())
                {
                    return Task.FromResult<AuditOutboxItem?>(null);
                }

                AuditOutboxItem claimed = current with
                {
                    Status = AuditOutboxStatus.IN_FLIGHT,
                    Version = current.Version + 1,
                    LeaseOwner = workerId,
                    LeaseUntilUtc = leaseUntilUtc.ToUniversalTime()
                };

                _active[item.OutboxSk] = claimed;
                return Task.FromResult<AuditOutboxItem?>(claimed);
            }
        }

        public Task DeleteAuditOutboxAsync(AuditOutboxItem item, CancellationToken cancellationToken)
        {
            if (FailNextDeleteOnce)
            {
                FailNextDeleteOnce = false;
                throw new InvalidOperationException("Simulated transient DynamoDB delete error");
            }

            lock (_gate)
            {
                if (_active.TryGetValue(item.OutboxSk, out AuditOutboxItem? current) &&
                    current.Version == item.Version &&
                    string.Equals(current.LeaseOwner, item.LeaseOwner, StringComparison.Ordinal))
                {
                    _active.Remove(item.OutboxSk);
                }
            }

            return Task.CompletedTask;
        }

        public Task RescheduleAuditOutboxAsync(
            AuditOutboxItem item,
            int newRetryCount,
            DateTimeOffset nextAttemptAtUtc,
            DateTimeOffset lastAttemptAtUtc,
            string lastError,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_active.TryGetValue(item.OutboxSk, out AuditOutboxItem? current) &&
                    current.Version == item.Version &&
                    string.Equals(current.LeaseOwner, item.LeaseOwner, StringComparison.Ordinal))
                {
                    _active[item.OutboxSk] = current with
                    {
                        Status = AuditOutboxStatus.PENDING,
                        RetryCount = newRetryCount,
                        Version = current.Version + 1,
                        NextAttemptAtUtc = nextAttemptAtUtc.ToUniversalTime(),
                        LastAttemptAtUtc = lastAttemptAtUtc.ToUniversalTime(),
                        LastError = lastError,
                        LeaseOwner = null,
                        LeaseUntilUtc = null,
                        FailureKind = AuditOutboxFailureKind.TRANSIENT
                    };
                }
            }

            return Task.CompletedTask;
        }

        public Task MoveToDeadLetterAsync(
            AuditOutboxItem item,
            int finalRetryCount,
            AuditOutboxFailureKind failureKind,
            DateTimeOffset failedAtUtc,
            string lastError,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_active.TryGetValue(item.OutboxSk, out AuditOutboxItem? current) &&
                    current.Version == item.Version &&
                    string.Equals(current.LeaseOwner, item.LeaseOwner, StringComparison.Ordinal))
                {
                    _active.Remove(item.OutboxSk);
                    _dlq[item.OutboxSk] = current with
                    {
                        Status = AuditOutboxStatus.DEAD_LETTER,
                        RetryCount = finalRetryCount,
                        Version = current.Version + 1,
                        LastAttemptAtUtc = failedAtUtc.ToUniversalTime(),
                        DeadLetteredAtUtc = failedAtUtc.ToUniversalTime(),
                        LastError = lastError,
                        LeaseOwner = null,
                        LeaseUntilUtc = null,
                        FailureKind = failureKind
                    };
                }
            }

            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AuditOutboxItem>> GetDeadLetterAuditOutboxAsync(
            int maxItems,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                List<AuditOutboxItem> items = _dlq.Values
                    .OrderByDescending(i => i.DeadLetteredAtUtc)
                    .Take(maxItems)
                    .ToList();
                return Task.FromResult<IReadOnlyList<AuditOutboxItem>>(items);
            }
        }
    }

    private sealed class ScriptedAuditClient(
        Func<AuditDispatchRequest, CancellationToken, Task<AuditDispatchResult>> handler) : IAuditClient
    {
        public Task<AuditDispatchResult> RecordAuditEventAsync(
            AuditDispatchRequest request,
            CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }

    private sealed class TestScopeFactory(ISupplierRepository repository, IAuditClient auditClient) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => new TestScope(repository, auditClient);

        private sealed class TestScope(ISupplierRepository repository, IAuditClient auditClient) : IServiceScope
        {
            public IServiceProvider ServiceProvider { get; } = new TestServiceProvider(repository, auditClient);
            public void Dispose() { }
        }

        private sealed class TestServiceProvider(ISupplierRepository repository, IAuditClient auditClient) : IServiceProvider
        {
            public object? GetService(Type serviceType)
            {
                if (serviceType == typeof(ISupplierRepository))
                {
                    return repository;
                }

                if (serviceType == typeof(IAuditClient))
                {
                    return auditClient;
                }

                return null;
            }
        }
    }

    private static AuditOutboxRelayService BuildRelay(
        ISupplierRepository repository,
        IAuditClient auditClient,
        TimeProvider timeProvider,
        AuditOutboxOptions? options = null)
    {
        return new AuditOutboxRelayService(
            new TestScopeFactory(repository, auditClient),
            Options.Create(options ?? new AuditOutboxOptions()),
            timeProvider,
            NullLogger<AuditOutboxRelayService>.Instance);
    }

    private static AuditOutboxItem CreateItem(string eventId, DateTimeOffset createdAt, DateTimeOffset? nextAttempt = null)
        => AuditOutboxItem.CreatePending(
            eventId: eventId,
            correlationId: $"corr-{eventId}",
            actorType: "USER",
            actorId: "local-analyst",
            actorRole: "PROCUREMENT_ANALYST",
            sourceService: "SupplierService",
            action: "SUPPLIER_CREATED",
            resourceType: "SUPPLIER",
            resourceId: $"sup_{eventId}",
            previousState: null,
            newState: "PROSPECT",
            payloadJson: "{}",
            createdAtUtc: createdAt,
            nextAttemptAtUtc: nextAttempt ?? createdAt);

    [Fact]
    public async Task FlushPendingAsync_ShouldDeliverPendingItemAndDeleteFromOutbox()
    {
        DateTimeOffset start = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);
        ThreadSafeInMemoryOutboxRepository repo = new();
        repo.SeedPending(CreateItem("evt_ok_1", start));

        List<string> deliveredIds = [];
        ScriptedAuditClient client = new((req, _) =>
        {
            deliveredIds.Add(req.EventId);
            return Task.FromResult(new AuditDispatchResult(true, req.EventId));
        });

        AuditOutboxRelayService relay = BuildRelay(repo, client, clock);
        OutboxFlushSummary summary = await relay.FlushPendingAsync(CancellationToken.None);

        Assert.Equal(1, summary.DeliveredCount);
        Assert.Equal(0, summary.DeadLetteredCount);
        Assert.Equal(new[] { "evt_ok_1" }, deliveredIds);
        Assert.Equal(0, repo.ActiveCount);
    }

    [Fact]
    public async Task FlushPendingAsync_ShouldIncrementRetryCountAndSucceedAfterTransientFailureAndBackoff()
    {
        DateTimeOffset start = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);
        ThreadSafeInMemoryOutboxRepository repo = new();
        AuditOutboxItem item = CreateItem("evt_retry_1", start);
        repo.SeedPending(item);

        int attempts = 0;
        ScriptedAuditClient client = new((req, _) =>
        {
            attempts++;
            if (attempts == 1)
            {
                return Task.FromResult(new AuditDispatchResult(false, req.EventId, "Unavailable", AuditFailureKind.Transient));
            }

            return Task.FromResult(new AuditDispatchResult(true, req.EventId));
        });

        AuditOutboxOptions opts = new()
        {
            MaxRetryAttempts = 3,
            BaseBackoffSeconds = 5,
            MaxBackoffSeconds = 60
        };
        AuditOutboxRelayService relay = BuildRelay(repo, client, clock, opts);

        OutboxFlushSummary first = await relay.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(1, first.RescheduledCount);
        AuditOutboxItem? afterFirst = repo.GetActive(item.OutboxSk);
        Assert.NotNull(afterFirst);
        Assert.Equal(1, afterFirst.RetryCount);
        Assert.Equal(AuditOutboxStatus.PENDING, afterFirst.Status);
        Assert.Equal("Unavailable", afterFirst.LastError);
        Assert.Equal(start.AddSeconds(5), afterFirst.NextAttemptAtUtc);

        // Before backoff elapses, relay must not re-attempt.
        clock.Advance(TimeSpan.FromSeconds(3));
        OutboxFlushSummary duringBackoff = await relay.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(0, duringBackoff.DeliveredCount);
        Assert.Equal(1, attempts);

        // After backoff elapses, relay delivers and removes outbox item.
        clock.Advance(TimeSpan.FromSeconds(2));
        OutboxFlushSummary second = await relay.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(1, second.DeliveredCount);
        Assert.Equal(0, repo.ActiveCount);
    }

    [Fact]
    public async Task FlushPendingAsync_ShouldTransitionToDeadLetter_WhenMaxRetriesExhausted()
    {
        DateTimeOffset start = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);
        ThreadSafeInMemoryOutboxRepository repo = new();
        AuditOutboxItem item = CreateItem("evt_exhaust_1", start);
        repo.SeedPending(item);

        ScriptedAuditClient client = new((req, _) =>
            Task.FromResult(new AuditDispatchResult(false, req.EventId, "DeadlineExceeded", AuditFailureKind.Transient)));

        AuditOutboxOptions opts = new()
        {
            MaxRetryAttempts = 3,
            BaseBackoffSeconds = 5,
            MaxBackoffSeconds = 60
        };
        AuditOutboxRelayService relay = BuildRelay(repo, client, clock, opts);

        // Attempt 1 -> RetryCount 1, backoff 5s
        OutboxFlushSummary flush1 = await relay.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(1, flush1.RescheduledCount);
        Assert.Equal(1, repo.GetActive(item.OutboxSk)?.RetryCount);
        Assert.Equal(start.AddSeconds(5), repo.GetActive(item.OutboxSk)?.NextAttemptAtUtc);

        // Attempt 2 -> RetryCount 2, backoff 10s
        clock.Advance(TimeSpan.FromSeconds(5));
        OutboxFlushSummary flush2 = await relay.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(1, flush2.RescheduledCount);
        Assert.Equal(2, repo.GetActive(item.OutboxSk)?.RetryCount);
        Assert.Equal(start.AddSeconds(15), repo.GetActive(item.OutboxSk)?.NextAttemptAtUtc);

        // Attempt 3 -> hits MaxRetryAttempts (3) -> moves to DEAD_LETTER
        clock.Advance(TimeSpan.FromSeconds(10));
        OutboxFlushSummary flush3 = await relay.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(1, flush3.DeadLetteredCount);
        Assert.Equal(0, repo.ActiveCount);

        IReadOnlyList<AuditOutboxItem> dlq = await repo.GetDeadLetterAuditOutboxAsync(10, CancellationToken.None);
        AuditOutboxItem deadLettered = Assert.Single(dlq);
        Assert.Equal("evt_exhaust_1", deadLettered.EventId);
        Assert.Equal(AuditOutboxStatus.DEAD_LETTER, deadLettered.Status);
        Assert.Equal(AuditOutboxFailureKind.RETRIES_EXHAUSTED, deadLettered.FailureKind);
        Assert.Equal(3, deadLettered.RetryCount);
        Assert.Equal("DeadlineExceeded", deadLettered.LastError);
    }

    [Fact]
    public async Task FlushPendingAsync_ShouldDeadLetterImmediately_OnPermanentGrpcFailure()
    {
        DateTimeOffset start = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);
        ThreadSafeInMemoryOutboxRepository repo = new();
        repo.SeedPending(CreateItem("evt_perm_1", start));

        int attempts = 0;
        ScriptedAuditClient client = new((req, _) =>
        {
            attempts++;
            return Task.FromResult(new AuditDispatchResult(
                false,
                req.EventId,
                "InvalidArgument: bad actor_type",
                AuditFailureKind.Permanent));
        });

        AuditOutboxRelayService relay = BuildRelay(repo, client, clock, new AuditOutboxOptions { MaxRetryAttempts = 5 });
        OutboxFlushSummary summary = await relay.FlushPendingAsync(CancellationToken.None);

        Assert.Equal(1, attempts);
        Assert.Equal(1, summary.DeadLetteredCount);
        Assert.Equal(0, summary.RescheduledCount);
        Assert.Equal(0, repo.ActiveCount);

        IReadOnlyList<AuditOutboxItem> dlq = await repo.GetDeadLetterAuditOutboxAsync(10, CancellationToken.None);
        AuditOutboxItem deadLettered = Assert.Single(dlq);
        Assert.Equal(AuditOutboxStatus.DEAD_LETTER, deadLettered.Status);
        Assert.Equal(AuditOutboxFailureKind.PERMANENT, deadLettered.FailureKind);
        Assert.Equal(1, deadLettered.RetryCount);
    }

    [Fact]
    public async Task FlushPendingAsync_ShouldIsolatePoisonAndBackoffItemsAndProcessNewerReadyItems()
    {
        DateTimeOffset t0 = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(t0);
        ThreadSafeInMemoryOutboxRepository repo = new();

        // Older poison item + older item currently in backoff + newer healthy items beyond BatchSize=2
        repo.SeedPending(CreateItem("evt_1_poison", t0, nextAttempt: t0));
        repo.SeedPending(CreateItem("evt_2_backoff", t0.AddSeconds(1), nextAttempt: t0.AddSeconds(30)));
        repo.SeedPending(CreateItem("evt_3_ready", t0.AddSeconds(2), nextAttempt: t0));
        repo.SeedPending(CreateItem("evt_4_ready", t0.AddSeconds(3), nextAttempt: t0));

        List<string> delivered = [];
        ScriptedAuditClient client = new((req, _) =>
        {
            if (req.EventId == "evt_1_poison")
            {
                return Task.FromResult(new AuditDispatchResult(false, req.EventId, "InvalidArgument", AuditFailureKind.Permanent));
            }

            delivered.Add(req.EventId);
            return Task.FromResult(new AuditDispatchResult(true, req.EventId));
        });

        AuditOutboxRelayService relay = BuildRelay(repo, client, clock, new AuditOutboxOptions { BatchSize = 2 });

        // First flush handles poison + evt_3_ready (skipping evt_2_backoff cleanly)
        OutboxFlushSummary first = await relay.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(1, first.DeadLetteredCount);
        Assert.Equal(1, first.DeliveredCount);
        Assert.Equal(new[] { "evt_3_ready" }, delivered);

        // Second flush delivers evt_4_ready even while evt_2_backoff is still waiting in backoff
        OutboxFlushSummary second = await relay.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(1, second.DeliveredCount);
        Assert.Equal(new[] { "evt_3_ready", "evt_4_ready" }, delivered);
        Assert.Equal(1, repo.ActiveCount); // only evt_2_backoff remains
    }

    [Fact]
    public async Task FlushPendingAsync_ShouldRecoverFromLeaseExpirationAndStayIdempotentOnDuplicateDelivery()
    {
        DateTimeOffset start = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);
        ThreadSafeInMemoryOutboxRepository repo = new();
        AuditOutboxItem item = CreateItem("evt_dup_1", start);
        repo.SeedPending(item);

        // Simulate AuditService idempotent store keyed by EventId
        HashSet<string> recordedAuditEvents = [];
        int rpcCalls = 0;

        ScriptedAuditClient client = new((req, _) =>
        {
            rpcCalls++;
            recordedAuditEvents.Add(req.EventId);
            return Task.FromResult(new AuditDispatchResult(true, req.EventId));
        });

        AuditOutboxOptions opts = new() { LeaseDurationSeconds = 30 };

        // Worker 1 delivers to AuditService, but crashes/fails before deleting outbox item
        repo.FailNextDeleteOnce = true;
        AuditOutboxRelayService crashedWorker = BuildRelay(repo, client, clock, opts);
        OutboxFlushSummary crashedFlush = await crashedWorker.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(0, crashedFlush.DeliveredCount);
        Assert.Equal(1, crashedFlush.SkippedCount);

        // A new relay instance restarts 10s later while lease is still active -> respects lease
        clock.Advance(TimeSpan.FromSeconds(10));
        AuditOutboxRelayService restartedWorker = BuildRelay(repo, client, clock, opts);
        OutboxFlushSummary beforeExpiry = await restartedWorker.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(0, beforeExpiry.DeliveredCount);
        Assert.Equal(1, rpcCalls);

        // Once the 30s lease expires, the restarted relay re-claims, idempotently re-delivers, and deletes the outbox item
        clock.Advance(TimeSpan.FromSeconds(21));
        OutboxFlushSummary afterExpiry = await restartedWorker.FlushPendingAsync(CancellationToken.None);
        Assert.Equal(1, afterExpiry.DeliveredCount);
        Assert.Equal(2, rpcCalls);
        Assert.Single(recordedAuditEvents);
        Assert.Equal(0, repo.ActiveCount);
    }

    [Fact]
    public async Task FlushPendingAsync_ShouldProcessEachItemExactlyOnce_WhenRelaysRunConcurrently()
    {
        DateTimeOffset start = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);
        ThreadSafeInMemoryOutboxRepository repo = new();

        for (int i = 1; i <= 6; i++)
        {
            repo.SeedPending(CreateItem($"evt_conc_{i}", start.AddMilliseconds(i), nextAttempt: start));
        }

        object deliveredLock = new();
        List<string> delivered = [];

        ScriptedAuditClient client = new(async (req, ct) =>
        {
            await Task.Delay(25, ct);
            lock (deliveredLock)
            {
                delivered.Add(req.EventId);
            }

            return new AuditDispatchResult(true, req.EventId);
        });

        AuditOutboxRelayService workerA = BuildRelay(repo, client, clock, new AuditOutboxOptions { BatchSize = 10 });
        AuditOutboxRelayService workerB = BuildRelay(repo, client, clock, new AuditOutboxOptions { BatchSize = 10 });

        OutboxFlushSummary[] summaries = await Task.WhenAll(
            workerA.FlushPendingAsync(CancellationToken.None),
            workerB.FlushPendingAsync(CancellationToken.None));

        Assert.Equal(6, summaries.Sum(s => s.DeliveredCount));
        Assert.Equal(6, delivered.Count);
        Assert.Equal(6, delivered.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(0, repo.ActiveCount);
    }

    [Fact]
    public async Task FlushPendingAsync_ShouldAllowOnlyOneClaimWinner_WhenWorkersInspectSamePendingSnapshot()
    {
        DateTimeOffset start = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        ManualTimeProvider clock = new(start);
        ThreadSafeInMemoryOutboxRepository inner = new();
        inner.SeedPending(CreateItem("evt_race_1", start, nextAttempt: start));

        BarrierSnapshotRepository barrierRepo = new(inner, expectedReaders: 2);
        int rpcCount = 0;
        ScriptedAuditClient client = new((req, _) =>
        {
            Interlocked.Increment(ref rpcCount);
            return Task.FromResult(new AuditDispatchResult(true, req.EventId));
        });

        AuditOutboxRelayService workerA = BuildRelay(barrierRepo, client, clock);
        AuditOutboxRelayService workerB = BuildRelay(barrierRepo, client, clock);

        OutboxFlushSummary[] summaries = await Task.WhenAll(
            workerA.FlushPendingAsync(CancellationToken.None),
            workerB.FlushPendingAsync(CancellationToken.None));

        Assert.Equal(1, rpcCount);
        Assert.Equal(1, summaries.Sum(s => s.DeliveredCount));
        Assert.Equal(1, summaries.Sum(s => s.SkippedCount));
        Assert.Equal(0, inner.ActiveCount);
    }

    private sealed class BarrierSnapshotRepository(ISupplierRepository inner, int expectedReaders) : ISupplierRepository
    {
        private readonly TaskCompletionSource _bothRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _readers;

        public Task<CreateSupplierPersistenceResult> CreateAsync(Supplier supplier, AuditOutboxItem outboxItem, string? idempotencyKey, string? requestHash, CancellationToken cancellationToken)
            => inner.CreateAsync(supplier, outboxItem, idempotencyKey, requestHash, cancellationToken);

        public Task<Supplier?> GetByIdAsync(string supplierId, CancellationToken cancellationToken)
            => inner.GetByIdAsync(supplierId, cancellationToken);

        public Task<PagedSuppliersResult> ListAsync(string? status, int limit, string? cursor, CancellationToken cancellationToken)
            => inner.ListAsync(status, limit, cursor, cancellationToken);

        public async Task<IReadOnlyList<AuditOutboxItem>> GetPendingAuditOutboxAsync(int maxItems, DateTimeOffset asOfUtc, CancellationToken cancellationToken)
        {
            IReadOnlyList<AuditOutboxItem> snapshot = await inner.GetPendingAuditOutboxAsync(maxItems, asOfUtc, cancellationToken);
            if (Interlocked.Increment(ref _readers) >= expectedReaders)
            {
                _bothRead.TrySetResult();
            }

            await _bothRead.Task.WaitAsync(cancellationToken);
            return snapshot;
        }

        public Task<AuditOutboxItem?> TryClaimAuditOutboxAsync(AuditOutboxItem item, string workerId, DateTimeOffset leaseUntilUtc, DateTimeOffset nowUtc, CancellationToken cancellationToken)
            => inner.TryClaimAuditOutboxAsync(item, workerId, leaseUntilUtc, nowUtc, cancellationToken);

        public Task DeleteAuditOutboxAsync(AuditOutboxItem item, CancellationToken cancellationToken)
            => inner.DeleteAuditOutboxAsync(item, cancellationToken);

        public Task RescheduleAuditOutboxAsync(AuditOutboxItem item, int newRetryCount, DateTimeOffset nextAttemptAtUtc, DateTimeOffset lastAttemptAtUtc, string lastError, CancellationToken cancellationToken)
            => inner.RescheduleAuditOutboxAsync(item, newRetryCount, nextAttemptAtUtc, lastAttemptAtUtc, lastError, cancellationToken);

        public Task MoveToDeadLetterAsync(AuditOutboxItem item, int finalRetryCount, AuditOutboxFailureKind failureKind, DateTimeOffset failedAtUtc, string lastError, CancellationToken cancellationToken)
            => inner.MoveToDeadLetterAsync(item, finalRetryCount, failureKind, failedAtUtc, lastError, cancellationToken);

        public Task<IReadOnlyList<AuditOutboxItem>> GetDeadLetterAuditOutboxAsync(int maxItems, CancellationToken cancellationToken)
            => inner.GetDeadLetterAuditOutboxAsync(maxItems, cancellationToken);
    }
}
