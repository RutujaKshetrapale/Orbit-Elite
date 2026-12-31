using Amazon.DynamoDBv2.Model;
using Orbit.BuildingBlocks.Errors;
using SupplierService.Application.Abstractions;
using SupplierService.Application.Commands;
using SupplierService.Domain.Entities;
using SupplierService.IntegrationTests.Support;
using Xunit;

namespace SupplierService.IntegrationTests;

[Trait("Category", "DynamoDbLocal")]
public sealed class DynamoDbSupplierRepositoryIntegrationTests
{
    private static AuditOutboxItem CreateOutbox(
        string eventId,
        string supplierId,
        DateTimeOffset createdAt,
        DateTimeOffset? nextAttemptAt = null)
        => AuditOutboxItem.CreatePending(
            eventId: eventId,
            correlationId: $"corr-{eventId}",
            actorType: "USER",
            actorId: "local-analyst",
            actorRole: "PROCUREMENT_ANALYST",
            sourceService: "SupplierService",
            action: "SUPPLIER_CREATED",
            resourceType: "SUPPLIER",
            resourceId: supplierId,
            previousState: null,
            newState: "PROSPECT",
            payloadJson: $"{{\"supplier_id\":\"{supplierId}\"}}",
            createdAtUtc: createdAt,
            nextAttemptAtUtc: nextAttemptAt ?? createdAt);

    [Fact]
    public async Task CreateAndGetById_ShouldPersistAllSupplierAttributes()
    {
        await using IsolatedSupplierDynamoDbScope scope = new();
        await scope.InitializeAsync();

        DateTimeOffset now = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
        Supplier supplier = Supplier.Create(
            "Helios Precision GmbH",
            "de",
            "DE123456789",
            "HRB-9911",
            RiskTier.HIGH,
            now);
        AuditOutboxItem outbox = CreateOutbox("evt_get_1", supplier.SupplierId, now);

        CreateSupplierPersistenceResult result = await scope.Repository.CreateAsync(
            supplier,
            outbox,
            idempotencyKey: null,
            requestHash: null,
            CancellationToken.None);

        Assert.False(result.CreatedFromIdempotency);

        Supplier? loaded = await scope.Repository.GetByIdAsync(supplier.SupplierId, CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal(supplier.SupplierId, loaded.SupplierId);
        Assert.Equal("Helios Precision GmbH", loaded.LegalName);
        Assert.Equal("DE", loaded.CountryCode);
        Assert.Equal("DE123456789", loaded.TaxId);
        Assert.Equal("HRB-9911", loaded.RegistrationNumber);
        Assert.Equal(RiskTier.HIGH, loaded.RiskTier);
        Assert.Equal(SupplierStatus.PROSPECT, loaded.OnboardingStatus);
        Assert.Equal(1, loaded.Version);

        Supplier? missing = await scope.Repository.GetByIdAsync("sup_missing_999", CancellationToken.None);
        Assert.Null(missing);
    }

    [Fact]
    public async Task ListAsync_ShouldQueryByStatusGsiWithCursorPagination()
    {
        await using IsolatedSupplierDynamoDbScope scope = new();
        await scope.InitializeAsync();

        DateTimeOffset baseTime = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
        for (int i = 1; i <= 3; i++)
        {
            DateTimeOffset created = baseTime.AddSeconds(i);
            Supplier supplier = Supplier.Create($"Supplier {i}", "US", null, null, RiskTier.LOW, created);
            await scope.Repository.CreateAsync(
                supplier,
                CreateOutbox($"evt_list_{i}", supplier.SupplierId, created),
                null,
                null,
                CancellationToken.None);
        }

        PagedSuppliersResult page1 = await scope.Repository.ListAsync("PROSPECT", limit: 2, cursor: null, CancellationToken.None);
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal("Supplier 3", page1.Items[0].LegalName);
        Assert.Equal("Supplier 2", page1.Items[1].LegalName);
        Assert.NotNull(page1.NextCursor);

        PagedSuppliersResult page2 = await scope.Repository.ListAsync("PROSPECT", limit: 2, cursor: page1.NextCursor, CancellationToken.None);
        Supplier onlyPage2 = Assert.Single(page2.Items);
        Assert.Equal("Supplier 1", onlyPage2.LegalName);
        Assert.Null(page2.NextCursor);

        PagedSuppliersResult emptyStatus = await scope.Repository.ListAsync("APPROVED", limit: 10, cursor: null, CancellationToken.None);
        Assert.Empty(emptyStatus.Items);
    }

    [Fact]
    public async Task CreateAsync_ShouldPersistSupplierOutboxAndIdempotencyAtomically_AndReplayIdempotently()
    {
        await using IsolatedSupplierDynamoDbScope scope = new();
        await scope.InitializeAsync();

        DateTimeOffset now = new(2026, 12, 29, 11, 0, 0, TimeSpan.Zero);
        Supplier firstCandidate = Supplier.Create("Apex Corp", "US", "US-TAX-1", "REG-10", RiskTier.MEDIUM, now);
        AuditOutboxItem firstOutbox = CreateOutbox("evt_atomic_1", firstCandidate.SupplierId, now);
        string firstHash = CreateSupplierRequestHasher.ComputeHash(firstCandidate);

        CreateSupplierPersistenceResult first = await scope.Repository.CreateAsync(
            firstCandidate,
            firstOutbox,
            "idemp-atomic-001",
            firstHash,
            CancellationToken.None);

        Assert.False(first.CreatedFromIdempotency);
        Assert.Equal("evt_atomic_1", first.AuditEventId);

        GetItemResponse storedIdemp = await scope.Client.GetItemAsync(new GetItemRequest
        {
            TableName = scope.TableName,
            Key = new Dictionary<string, AttributeValue>
            {
                ["PK"] = new AttributeValue { S = "IDEMP#SUPPLIER#idemp-atomic-001" },
                ["SK"] = new AttributeValue { S = "META" }
            },
            ConsistentRead = true
        });
        Assert.Equal(firstHash, storedIdemp.Item["request_hash"].S);

        // Retry with same Idempotency-Key and canonical-equivalent payload (whitespace / case differences)
        Supplier secondCandidate = Supplier.Create("  Apex Corp ", "us", "US-TAX-1", " REG-10 ", RiskTier.MEDIUM, now.AddSeconds(2));
        AuditOutboxItem secondOutbox = CreateOutbox("evt_atomic_2", secondCandidate.SupplierId, now.AddSeconds(2));

        CreateSupplierPersistenceResult replay = await scope.Repository.CreateAsync(
            secondCandidate,
            secondOutbox,
            "idemp-atomic-001",
            CreateSupplierRequestHasher.ComputeHash(secondCandidate),
            CancellationToken.None);

        Assert.True(replay.CreatedFromIdempotency);
        Assert.Equal(firstCandidate.SupplierId, replay.Supplier.SupplierId);
        Assert.Equal("evt_atomic_1", replay.AuditEventId);

        Assert.Null(await scope.Repository.GetByIdAsync(secondCandidate.SupplierId, CancellationToken.None));

        IReadOnlyList<AuditOutboxItem> pending = await scope.Repository.GetPendingAuditOutboxAsync(10, now.AddSeconds(5), CancellationToken.None);
        AuditOutboxItem onlyOutbox = Assert.Single(pending);
        Assert.Equal("evt_atomic_1", onlyOutbox.EventId);
    }

    [Fact]
    public async Task CreateAsync_ShouldThrowConflict_WhenSameIdempotencyKeyUsedWithDifferentFields()
    {
        await using IsolatedSupplierDynamoDbScope scope = new();
        await scope.InitializeAsync();

        DateTimeOffset now = new(2026, 12, 29, 11, 15, 0, TimeSpan.Zero);
        Supplier original = Supplier.Create("Baseline Co", "US", "TAX-100", "REG-100", RiskTier.MEDIUM, now);
        await scope.Repository.CreateAsync(
            original,
            CreateOutbox("evt_base_1", original.SupplierId, now),
            "idemp-conflict-fields-01",
            CreateSupplierRequestHasher.ComputeHash(original),
            CancellationToken.None);

        Supplier[] conflictingVariants =
        [
            Supplier.Create("Changed Legal Name", "US", "TAX-100", "REG-100", RiskTier.MEDIUM, now.AddSeconds(1)),
            Supplier.Create("Baseline Co", "DE", "TAX-100", "REG-100", RiskTier.MEDIUM, now.AddSeconds(2)),
            Supplier.Create("Baseline Co", "US", "TAX-999", "REG-100", RiskTier.MEDIUM, now.AddSeconds(3)),
            Supplier.Create("Baseline Co", "US", "TAX-100", "REG-999", RiskTier.MEDIUM, now.AddSeconds(4)),
            Supplier.Create("Baseline Co", "US", "TAX-100", "REG-100", RiskTier.HIGH, now.AddSeconds(5))
        ];

        for (int i = 0; i < conflictingVariants.Length; i++)
        {
            Supplier variant = conflictingVariants[i];
            OrbitConflictException ex = await Assert.ThrowsAsync<OrbitConflictException>(() =>
                scope.Repository.CreateAsync(
                    variant,
                    CreateOutbox($"evt_conflict_var_{i}", variant.SupplierId, now.AddSeconds(i + 1)),
                    "idemp-conflict-fields-01",
                    CreateSupplierRequestHasher.ComputeHash(variant),
                    CancellationToken.None));

            Assert.Equal("IDEMPOTENCY_KEY_CONFLICT", ex.Code);
            Assert.Null(await scope.Repository.GetByIdAsync(variant.SupplierId, CancellationToken.None));
        }

        PagedSuppliersResult stored = await scope.Repository.ListAsync(null, 10, null, CancellationToken.None);
        Supplier onlySupplier = Assert.Single(stored.Items);
        Assert.Equal(original.SupplierId, onlySupplier.SupplierId);
    }

    [Fact]
    public async Task CreateAsync_ShouldCreateIndependentSuppliers_WhenDifferentKeysUsedWithIdenticalPayloads()
    {
        await using IsolatedSupplierDynamoDbScope scope = new();
        await scope.InitializeAsync();

        DateTimeOffset now = new(2026, 12, 29, 11, 20, 0, TimeSpan.Zero);
        Supplier first = Supplier.Create("Identical Corp", "GB", "GB123", "REG-GB", RiskTier.LOW, now);
        Supplier second = Supplier.Create("Identical Corp", "GB", "GB123", "REG-GB", RiskTier.LOW, now.AddSeconds(1));

        CreateSupplierPersistenceResult r1 = await scope.Repository.CreateAsync(
            first,
            CreateOutbox("evt_ind_1", first.SupplierId, now),
            "idemp-ind-001",
            CreateSupplierRequestHasher.ComputeHash(first),
            CancellationToken.None);

        CreateSupplierPersistenceResult r2 = await scope.Repository.CreateAsync(
            second,
            CreateOutbox("evt_ind_2", second.SupplierId, now.AddSeconds(1)),
            "idemp-ind-002",
            CreateSupplierRequestHasher.ComputeHash(second),
            CancellationToken.None);

        Assert.False(r1.CreatedFromIdempotency);
        Assert.False(r2.CreatedFromIdempotency);
        Assert.NotEqual(r1.Supplier.SupplierId, r2.Supplier.SupplierId);

        PagedSuppliersResult stored = await scope.Repository.ListAsync(null, 10, null, CancellationToken.None);
        Assert.Equal(2, stored.Items.Count);
    }

    [Fact]
    public async Task CreateAsync_ShouldDeduplicateConcurrentSameKeySamePayloadRequests()
    {
        await using IsolatedSupplierDynamoDbScope scope = new();
        await scope.InitializeAsync();

        DateTimeOffset now = new(2026, 12, 29, 11, 25, 0, TimeSpan.Zero);
        const string key = "idemp-conc-same-01";

        Task<CreateSupplierPersistenceResult>[] tasks = Enumerable.Range(1, 4)
            .Select(i =>
            {
                Supplier candidate = Supplier.Create("Concurrent Match Ltd", "US", "US-888", "REG-888", RiskTier.MEDIUM, now.AddMilliseconds(i));
                AuditOutboxItem outbox = CreateOutbox($"evt_conc_same_{i}", candidate.SupplierId, now.AddMilliseconds(i));
                return scope.Repository.CreateAsync(
                    candidate,
                    outbox,
                    key,
                    CreateSupplierRequestHasher.ComputeHash(candidate),
                    CancellationToken.None);
            })
            .ToArray();

        CreateSupplierPersistenceResult[] results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => !r.CreatedFromIdempotency));
        Assert.Equal(3, results.Count(r => r.CreatedFromIdempotency));

        string winningSupplierId = results.Single(r => !r.CreatedFromIdempotency).Supplier.SupplierId;
        Assert.All(results, r => Assert.Equal(winningSupplierId, r.Supplier.SupplierId));

        PagedSuppliersResult stored = await scope.Repository.ListAsync(null, 10, null, CancellationToken.None);
        Assert.Single(stored.Items);

        IReadOnlyList<AuditOutboxItem> pending = await scope.Repository.GetPendingAuditOutboxAsync(10, now.AddMinutes(1), CancellationToken.None);
        Assert.Single(pending);
    }

    [Fact]
    public async Task CreateAsync_ShouldPreventWrongReplayOnConcurrentConflictingPayloads()
    {
        await using IsolatedSupplierDynamoDbScope scope = new();
        await scope.InitializeAsync();

        DateTimeOffset now = new(2026, 12, 29, 11, 28, 0, TimeSpan.Zero);
        const string key = "idemp-conc-conflict-01";

        Supplier candidateA = Supplier.Create("Alpha Entity Ltd", "US", "TAX-A", null, RiskTier.LOW, now);
        Supplier candidateB = Supplier.Create("Beta Entity Ltd", "DE", "TAX-B", null, RiskTier.HIGH, now.AddMilliseconds(1));

        Task<(bool Success, CreateSupplierPersistenceResult? Result, OrbitConflictException? Conflict)> RunCreate(Supplier candidate, string eventId)
            => Task.Run(async () =>
            {
                try
                {
                    CreateSupplierPersistenceResult res = await scope.Repository.CreateAsync(
                        candidate,
                        CreateOutbox(eventId, candidate.SupplierId, candidate.CreatedAt),
                        key,
                        CreateSupplierRequestHasher.ComputeHash(candidate),
                        CancellationToken.None);
                    return (true, (CreateSupplierPersistenceResult?)res, (OrbitConflictException?)null);
                }
                catch (OrbitConflictException ex)
                {
                    return (false, (CreateSupplierPersistenceResult?)null, (OrbitConflictException?)ex);
                }
            });

        (bool Success, CreateSupplierPersistenceResult? Result, OrbitConflictException? Conflict)[] outcomes = await Task.WhenAll(
            RunCreate(candidateA, "evt_conc_a"),
            RunCreate(candidateB, "evt_conc_b"));

        Assert.Equal(1, outcomes.Count(o => o.Success));
        Assert.Equal(1, outcomes.Count(o => !o.Success));

        CreateSupplierPersistenceResult winner = outcomes.Single(o => o.Success).Result!;
        OrbitConflictException loserConflict = outcomes.Single(o => !o.Success).Conflict!;

        Assert.False(winner.CreatedFromIdempotency);
        Assert.Contains(loserConflict.Code, new[] { "IDEMPOTENCY_KEY_CONFLICT", "SUPPLIER_CREATE_CONFLICT" });

        PagedSuppliersResult stored = await scope.Repository.ListAsync(null, 10, null, CancellationToken.None);
        Supplier onlyStored = Assert.Single(stored.Items);
        Assert.Equal(winner.Supplier.SupplierId, onlyStored.SupplierId);
    }

    [Fact]
    public async Task CreateAsync_ShouldRollBackEntireTransaction_WhenOutboxPutConditionFails()
    {
        await using IsolatedSupplierDynamoDbScope scope = new();
        await scope.InitializeAsync();

        DateTimeOffset now = new(2026, 12, 29, 11, 30, 0, TimeSpan.Zero);
        Supplier existing = Supplier.Create("Existing Seed", "GB", null, null, RiskTier.LOW, now);
        AuditOutboxItem conflictingOutbox = CreateOutbox("evt_conflict_sk", existing.SupplierId, now);
        await scope.Repository.CreateAsync(
            existing,
            conflictingOutbox,
            "idemp-seed-1",
            CreateSupplierRequestHasher.ComputeHash(existing),
            CancellationToken.None);

        // Force outbox Put condition (attribute_not_exists(PK) AND attribute_not_exists(SK)) to fail
        Supplier rolledBackCandidate = Supplier.Create("Rolled Back Supplier", "GB", null, null, RiskTier.HIGH, now);
        AuditOutboxItem duplicateSkOutbox = CreateOutbox("evt_conflict_sk", rolledBackCandidate.SupplierId, now);

        await Assert.ThrowsAsync<OrbitConflictException>(() =>
            scope.Repository.CreateAsync(
                rolledBackCandidate,
                duplicateSkOutbox,
                "idemp-should-rollback-1",
                CreateSupplierRequestHasher.ComputeHash(rolledBackCandidate),
                CancellationToken.None));

        // Verify Supplier write was rolled back
        Assert.Null(await scope.Repository.GetByIdAsync(rolledBackCandidate.SupplierId, CancellationToken.None));

        // Verify Idempotency key was also rolled back and can now succeed cleanly with a fresh outbox SK
        AuditOutboxItem freshOutbox = CreateOutbox("evt_conflict_recovered", rolledBackCandidate.SupplierId, now.AddSeconds(1));
        CreateSupplierPersistenceResult recovered = await scope.Repository.CreateAsync(
            rolledBackCandidate,
            freshOutbox,
            "idemp-should-rollback-1",
            CreateSupplierRequestHasher.ComputeHash(rolledBackCandidate),
            CancellationToken.None);

        Assert.False(recovered.CreatedFromIdempotency);
        Assert.NotNull(await scope.Repository.GetByIdAsync(rolledBackCandidate.SupplierId, CancellationToken.None));
    }

    [Fact]
    public async Task OutboxClaimLeaseExpiryRescheduleAndDeadLetter_ShouldWorkAgainstDynamoDbLocal()
    {
        await using IsolatedSupplierDynamoDbScope scope = new();
        await scope.InitializeAsync();

        DateTimeOffset t0 = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        Supplier supplier = Supplier.Create("Outbox Lifecycle Ltd", "IN", null, null, RiskTier.MEDIUM, t0);
        AuditOutboxItem outbox = CreateOutbox("evt_lifecycle_1", supplier.SupplierId, t0);
        await scope.Repository.CreateAsync(supplier, outbox, null, null, CancellationToken.None);

        IReadOnlyList<AuditOutboxItem> initial = await scope.Repository.GetPendingAuditOutboxAsync(10, t0, CancellationToken.None);
        AuditOutboxItem pending = Assert.Single(initial);

        // 1. Conditional claim: worker-1 succeeds, worker-2 fails
        AuditOutboxItem? claim1 = await scope.Repository.TryClaimAuditOutboxAsync(pending, "worker-1", t0.AddSeconds(30), t0, CancellationToken.None);
        AuditOutboxItem? claim2 = await scope.Repository.TryClaimAuditOutboxAsync(pending, "worker-2", t0.AddSeconds(30), t0, CancellationToken.None);

        Assert.NotNull(claim1);
        Assert.Null(claim2);
        Assert.Equal(AuditOutboxStatus.IN_FLIGHT, claim1.Status);
        Assert.Equal(2, claim1.Version);
        Assert.Equal("worker-1", claim1.LeaseOwner);

        // 2. While lease is active, GetPendingAuditOutboxAsync excludes it; once expired, worker-2 can reclaim
        Assert.Empty(await scope.Repository.GetPendingAuditOutboxAsync(10, t0.AddSeconds(15), CancellationToken.None));

        IReadOnlyList<AuditOutboxItem> afterExpiry = await scope.Repository.GetPendingAuditOutboxAsync(10, t0.AddSeconds(31), CancellationToken.None);
        AuditOutboxItem expiredItem = Assert.Single(afterExpiry);
        AuditOutboxItem? reclaimed = await scope.Repository.TryClaimAuditOutboxAsync(
            expiredItem,
            "worker-2",
            t0.AddSeconds(61),
            t0.AddSeconds(31),
            CancellationToken.None);

        Assert.NotNull(reclaimed);
        Assert.Equal(3, reclaimed.Version);
        Assert.Equal("worker-2", reclaimed.LeaseOwner);

        // 3. Reschedule with retry count increment and backoff filtering
        DateTimeOffset retryAt = t0.AddSeconds(41);
        await scope.Repository.RescheduleAuditOutboxAsync(
            reclaimed,
            newRetryCount: 1,
            nextAttemptAtUtc: retryAt,
            lastAttemptAtUtc: t0.AddSeconds(31),
            lastError: "Unavailable: AuditService down",
            CancellationToken.None);

        Assert.Empty(await scope.Repository.GetPendingAuditOutboxAsync(10, t0.AddSeconds(35), CancellationToken.None));

        IReadOnlyList<AuditOutboxItem> readyAfterBackoff = await scope.Repository.GetPendingAuditOutboxAsync(10, retryAt, CancellationToken.None);
        AuditOutboxItem rescheduled = Assert.Single(readyAfterBackoff);
        Assert.Equal(1, rescheduled.RetryCount);
        Assert.Equal(AuditOutboxStatus.PENDING, rescheduled.Status);
        Assert.Equal("Unavailable: AuditService down", rescheduled.LastError);
        Assert.Null(rescheduled.LeaseOwner);

        // 4. Claim again and atomically transition to DEAD_LETTER
        AuditOutboxItem? claimForDlq = await scope.Repository.TryClaimAuditOutboxAsync(rescheduled, "worker-3", retryAt.AddSeconds(30), retryAt, CancellationToken.None);
        Assert.NotNull(claimForDlq);

        await scope.Repository.MoveToDeadLetterAsync(
            claimForDlq,
            finalRetryCount: 5,
            AuditOutboxFailureKind.RETRIES_EXHAUSTED,
            retryAt,
            "Retries exhausted",
            CancellationToken.None);

        Assert.Empty(await scope.Repository.GetPendingAuditOutboxAsync(10, retryAt.AddMinutes(10), CancellationToken.None));

        IReadOnlyList<AuditOutboxItem> dlq = await scope.Repository.GetDeadLetterAuditOutboxAsync(10, CancellationToken.None);
        AuditOutboxItem dead = Assert.Single(dlq);
        Assert.Equal("evt_lifecycle_1", dead.EventId);
        Assert.Equal(AuditOutboxStatus.DEAD_LETTER, dead.Status);
        Assert.Equal(AuditOutboxFailureKind.RETRIES_EXHAUSTED, dead.FailureKind);
        Assert.Equal(5, dead.RetryCount);
    }

    [Fact]
    public async Task GetPendingAuditOutboxAsync_ShouldPaginatePastBackoffItemsToReturnNewerReadyItems()
    {
        await using IsolatedSupplierDynamoDbScope scope = new();
        await scope.InitializeAsync();

        DateTimeOffset t0 = new(2026, 12, 29, 13, 0, 0, TimeSpan.Zero);

        // Seed 28 items in future backoff ahead of 4 ready items (exceeds single page Limit=25)
        for (int i = 1; i <= 28; i++)
        {
            DateTimeOffset created = t0.AddMilliseconds(i);
            Supplier supplier = Supplier.Create($"Backoff Co {i}", "US", null, null, RiskTier.LOW, created);
            await scope.Repository.CreateAsync(
                supplier,
                CreateOutbox($"evt_bo_{i:D2}", supplier.SupplierId, created, nextAttemptAt: t0.AddMinutes(5)),
                null,
                null,
                CancellationToken.None);
        }

        for (int i = 1; i <= 4; i++)
        {
            DateTimeOffset created = t0.AddSeconds(1).AddMilliseconds(i);
            Supplier supplier = Supplier.Create($"Ready Co {i}", "US", null, null, RiskTier.LOW, created);
            await scope.Repository.CreateAsync(
                supplier,
                CreateOutbox($"evt_ready_{i}", supplier.SupplierId, created, nextAttemptAt: t0),
                null,
                null,
                CancellationToken.None);
        }

        IReadOnlyList<AuditOutboxItem> ready = await scope.Repository.GetPendingAuditOutboxAsync(maxItems: 4, asOfUtc: t0.AddSeconds(2), CancellationToken.None);

        Assert.Equal(4, ready.Count);
        Assert.Equal(new[] { "evt_ready_1", "evt_ready_2", "evt_ready_3", "evt_ready_4" }, ready.Select(r => r.EventId).ToArray());
    }
}
