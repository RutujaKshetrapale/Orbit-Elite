using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Orbit.BuildingBlocks.DynamoDb;
using Orbit.BuildingBlocks.Errors;
using SupplierService.Application.Abstractions;
using SupplierService.Application.Commands;
using SupplierService.Domain.Entities;
using SupplierService.Infrastructure.Persistence;
using Xunit;

namespace SupplierService.UnitTests;

public sealed class DynamoDbSupplierRepositoryTests
{
    private readonly IAmazonDynamoDB _dynamoMock = Substitute.For<IAmazonDynamoDB>();

    private DynamoDbSupplierRepository CreateRepository() => new(
        _dynamoMock,
        Options.Create(new DynamoDbOptions { TableName = "orbit-local-suppliers" }),
        NullLogger<DynamoDbSupplierRepository>.Instance);

    private static (Supplier Supplier, AuditOutboxItem Outbox) CreateSamplePair()
    {
        DateTimeOffset now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        Supplier supplier = Supplier.Create("Apex Logistics", "US", null, null, RiskTier.MEDIUM, now);
        AuditOutboxItem outbox = AuditOutboxItem.CreatePending(
            "evt_repo_1",
            "corr-repo-1",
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
            now,
            now.AddSeconds(5));
        return (supplier, outbox);
    }

    [Fact]
    public async Task CreateAsync_ShouldWriteSupplierOutboxAndIdempotencyInSingleTransaction()
    {
        (Supplier supplier, AuditOutboxItem outbox) = CreateSamplePair();
        string expectedHash = CreateSupplierRequestHasher.ComputeHash(supplier);
        TransactWriteItemsRequest? captured = null;

        _dynamoMock.TransactWriteItemsAsync(
                Arg.Do<TransactWriteItemsRequest>(r => captured = r),
                Arg.Any<CancellationToken>())
            .Returns(new TransactWriteItemsResponse());

        DynamoDbSupplierRepository repo = CreateRepository();
        CreateSupplierPersistenceResult result = await repo.CreateAsync(
            supplier,
            outbox,
            "idemp-repo-1",
            expectedHash,
            CancellationToken.None);

        Assert.False(result.CreatedFromIdempotency);
        Assert.Equal("evt_repo_1", result.AuditEventId);
        Assert.NotNull(captured);
        Assert.Equal(3, captured.TransactItems.Count);
        Assert.Contains(captured.TransactItems, t => t.Put.Item["PK"].S == $"SUP#{supplier.SupplierId}");
        Assert.Contains(captured.TransactItems, t => t.Put.Item["PK"].S == "OUTBOX#AUDIT");
        TransactWriteItem idempPut = Assert.Single(captured.TransactItems, t => t.Put.Item["PK"].S == "IDEMP#SUPPLIER#idemp-repo-1");
        Assert.Equal(expectedHash, idempPut.Put.Item["request_hash"].S);
    }

    [Fact]
    public async Task CreateAsync_ShouldThrowDependencyUnavailable_WhenAtomicTransactionFails()
    {
        (Supplier supplier, AuditOutboxItem outbox) = CreateSamplePair();

        _dynamoMock.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new AmazonDynamoDBException("ProvisionedThroughputExceeded"));

        DynamoDbSupplierRepository repo = CreateRepository();

        await Assert.ThrowsAsync<OrbitDependencyUnavailableException>(() =>
            repo.CreateAsync(supplier, outbox, "idemp-fail-1", CreateSupplierRequestHasher.ComputeHash(supplier), CancellationToken.None));
    }

    [Fact]
    public async Task CreateAsync_ShouldReturnIdempotentReplay_WhenTransactionCanceledAndRequestHashMatches()
    {
        (Supplier original, AuditOutboxItem outbox) = CreateSamplePair();
        string requestHash = CreateSupplierRequestHasher.ComputeHash(original);

        _dynamoMock.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TransactionCanceledException("ConditionalCheckFailed"));

        _dynamoMock.GetItemAsync(
                Arg.Is<GetItemRequest>(r => r.Key["PK"].S == "IDEMP#SUPPLIER#idemp-match-1"),
                Arg.Any<CancellationToken>())
            .Returns(new GetItemResponse
            {
                Item = new Dictionary<string, AttributeValue>
                {
                    ["PK"] = new AttributeValue { S = "IDEMP#SUPPLIER#idemp-match-1" },
                    ["SK"] = new AttributeValue { S = "META" },
                    ["supplier_id"] = new AttributeValue { S = original.SupplierId },
                    ["audit_event_id"] = new AttributeValue { S = "evt_original_1" },
                    ["request_hash"] = new AttributeValue { S = requestHash }
                }
            });

        _dynamoMock.GetItemAsync(
                Arg.Is<GetItemRequest>(r => r.Key["PK"].S == $"SUP#{original.SupplierId}"),
                Arg.Any<CancellationToken>())
            .Returns(new GetItemResponse
            {
                Item = new Dictionary<string, AttributeValue>
                {
                    ["PK"] = new AttributeValue { S = $"SUP#{original.SupplierId}" },
                    ["SK"] = new AttributeValue { S = "META" },
                    ["supplier_id"] = new AttributeValue { S = original.SupplierId },
                    ["legal_name"] = new AttributeValue { S = original.LegalName },
                    ["country_code"] = new AttributeValue { S = original.CountryCode },
                    ["risk_tier"] = new AttributeValue { S = original.RiskTier.ToString() },
                    ["onboarding_status"] = new AttributeValue { S = original.OnboardingStatus.ToString() },
                    ["version"] = new AttributeValue { N = "1" },
                    ["created_at"] = new AttributeValue { S = original.CreatedAt.ToString("O", CultureInfo.InvariantCulture) },
                    ["updated_at"] = new AttributeValue { S = original.UpdatedAt.ToString("O", CultureInfo.InvariantCulture) }
                }
            });

        DynamoDbSupplierRepository repo = CreateRepository();
        CreateSupplierPersistenceResult result = await repo.CreateAsync(
            original,
            outbox,
            "idemp-match-1",
            requestHash,
            CancellationToken.None);

        Assert.True(result.CreatedFromIdempotency);
        Assert.Equal(original.SupplierId, result.Supplier.SupplierId);
        Assert.Equal("evt_original_1", result.AuditEventId);
    }

    [Fact]
    public async Task CreateAsync_ShouldThrowConflict_WhenTransactionCanceledAndRequestHashDiffers()
    {
        (Supplier newCandidate, AuditOutboxItem outbox) = CreateSamplePair();

        _dynamoMock.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TransactionCanceledException("ConditionalCheckFailed"));

        _dynamoMock.GetItemAsync(
                Arg.Is<GetItemRequest>(r => r.Key["PK"].S == "IDEMP#SUPPLIER#idemp-mismatch-1"),
                Arg.Any<CancellationToken>())
            .Returns(new GetItemResponse
            {
                Item = new Dictionary<string, AttributeValue>
                {
                    ["PK"] = new AttributeValue { S = "IDEMP#SUPPLIER#idemp-mismatch-1" },
                    ["SK"] = new AttributeValue { S = "META" },
                    ["supplier_id"] = new AttributeValue { S = "sup_existing_1" },
                    ["audit_event_id"] = new AttributeValue { S = "evt_original_1" },
                    ["request_hash"] = new AttributeValue { S = new string('a', 64) }
                }
            });

        DynamoDbSupplierRepository repo = CreateRepository();

        OrbitConflictException ex = await Assert.ThrowsAsync<OrbitConflictException>(() =>
            repo.CreateAsync(
                newCandidate,
                outbox,
                "idemp-mismatch-1",
                CreateSupplierRequestHasher.ComputeHash(newCandidate),
                CancellationToken.None));

        Assert.Equal("IDEMPOTENCY_KEY_CONFLICT", ex.Code);
    }

    [Fact]
    public async Task CreateAsync_ShouldRetryBoundedlyAndReplay_WhenTransactionConflictOccursBeforeWinnerCommits()
    {
        (Supplier original, AuditOutboxItem outbox) = CreateSamplePair();
        string requestHash = CreateSupplierRequestHasher.ComputeHash(original);

        int transactAttempt = 0;
        _dynamoMock.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                transactAttempt++;
                if (transactAttempt == 1)
                {
                    return Task.FromException<TransactWriteItemsResponse>(
                        new TransactionCanceledException("TransactionConflict")
                        {
                            CancellationReasons =
                            [
                                new CancellationReason { Code = "None" },
                                new CancellationReason { Code = "None" },
                                new CancellationReason { Code = "TransactionConflict" }
                            ]
                        });
                }

                return Task.FromException<TransactWriteItemsResponse>(
                    new TransactionCanceledException("ConditionalCheckFailed")
                    {
                        CancellationReasons =
                        [
                            new CancellationReason { Code = "None" },
                            new CancellationReason { Code = "None" },
                            new CancellationReason { Code = "ConditionalCheckFailed" }
                        ]
                    });
            });

        int getIdempAttempt = 0;
        _dynamoMock.GetItemAsync(
                Arg.Is<GetItemRequest>(r => r.Key["PK"].S == "IDEMP#SUPPLIER#idemp-race-retry-1"),
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                getIdempAttempt++;
                if (getIdempAttempt == 1)
                {
                    return new GetItemResponse { Item = [] };
                }

                return new GetItemResponse
                {
                    Item = new Dictionary<string, AttributeValue>
                    {
                        ["PK"] = new AttributeValue { S = "IDEMP#SUPPLIER#idemp-race-retry-1" },
                        ["SK"] = new AttributeValue { S = "META" },
                        ["supplier_id"] = new AttributeValue { S = original.SupplierId },
                        ["audit_event_id"] = new AttributeValue { S = "evt_winner_1" },
                        ["request_hash"] = new AttributeValue { S = requestHash }
                    }
                };
            });

        _dynamoMock.GetItemAsync(
                Arg.Is<GetItemRequest>(r => r.Key["PK"].S == $"SUP#{original.SupplierId}"),
                Arg.Any<CancellationToken>())
            .Returns(new GetItemResponse
            {
                Item = new Dictionary<string, AttributeValue>
                {
                    ["PK"] = new AttributeValue { S = $"SUP#{original.SupplierId}" },
                    ["SK"] = new AttributeValue { S = "META" },
                    ["supplier_id"] = new AttributeValue { S = original.SupplierId },
                    ["legal_name"] = new AttributeValue { S = original.LegalName },
                    ["country_code"] = new AttributeValue { S = original.CountryCode },
                    ["risk_tier"] = new AttributeValue { S = original.RiskTier.ToString() },
                    ["onboarding_status"] = new AttributeValue { S = original.OnboardingStatus.ToString() },
                    ["version"] = new AttributeValue { N = "1" },
                    ["created_at"] = new AttributeValue { S = original.CreatedAt.ToString("O", CultureInfo.InvariantCulture) },
                    ["updated_at"] = new AttributeValue { S = original.UpdatedAt.ToString("O", CultureInfo.InvariantCulture) }
                }
            });

        DynamoDbSupplierRepository repo = CreateRepository();
        CreateSupplierPersistenceResult result = await repo.CreateAsync(
            original,
            outbox,
            "idemp-race-retry-1",
            requestHash,
            CancellationToken.None);

        Assert.Equal(2, transactAttempt);
        Assert.True(result.CreatedFromIdempotency);
        Assert.Equal(original.SupplierId, result.Supplier.SupplierId);
        Assert.Equal("evt_winner_1", result.AuditEventId);
    }

    [Fact]
    public async Task CreateAsync_ShouldCancelDuringTransactionConflictRetry_WhenTokenCancelled()
    {
        (Supplier candidate, AuditOutboxItem outbox) = CreateSamplePair();
        using CancellationTokenSource cts = new();

        _dynamoMock.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                cts.Cancel();
                return Task.FromException<TransactWriteItemsResponse>(
                    new TransactionCanceledException("TransactionConflict")
                    {
                        CancellationReasons =
                        [
                            new CancellationReason { Code = "None" },
                            new CancellationReason { Code = "None" },
                            new CancellationReason { Code = "TransactionConflict" }
                        ]
                    });
            });

        _dynamoMock.GetItemAsync(Arg.Any<GetItemRequest>(), Arg.Any<CancellationToken>())
            .Returns(new GetItemResponse { Item = [] });

        DynamoDbSupplierRepository repo = CreateRepository();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repo.CreateAsync(
                candidate,
                outbox,
                "idemp-race-cancel-1",
                CreateSupplierRequestHasher.ComputeHash(candidate),
                cts.Token));
    }

    [Fact]
    public async Task CreateAsync_ShouldRejectMalformedIdempotencyRecordWithoutRequestHash()
    {
        (Supplier candidate, AuditOutboxItem outbox) = CreateSamplePair();

        _dynamoMock.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TransactionCanceledException("ConditionalCheckFailed"));

        _dynamoMock.GetItemAsync(
                Arg.Is<GetItemRequest>(r => r.Key["PK"].S == "IDEMP#SUPPLIER#idemp-malformed-1"),
                Arg.Any<CancellationToken>())
            .Returns(new GetItemResponse
            {
                Item = new Dictionary<string, AttributeValue>
                {
                    ["PK"] = new AttributeValue { S = "IDEMP#SUPPLIER#idemp-malformed-1" },
                    ["SK"] = new AttributeValue { S = "META" },
                    ["supplier_id"] = new AttributeValue { S = "sup_legacy_1" }
                }
            });

        DynamoDbSupplierRepository repo = CreateRepository();

        OrbitConflictException ex = await Assert.ThrowsAsync<OrbitConflictException>(() =>
            repo.CreateAsync(
                candidate,
                outbox,
                "idemp-malformed-1",
                CreateSupplierRequestHasher.ComputeHash(candidate),
                CancellationToken.None));

        Assert.Equal("IDEMPOTENCY_KEY_CONFLICT", ex.Code);
    }

    [Fact]
    public async Task CreateAsync_ShouldStopAfterFourAttemptsAndThrowConflict_WhenTransactionConflictPersists()
    {
        (Supplier candidate, AuditOutboxItem outbox) = CreateSamplePair();
        string requestHash = CreateSupplierRequestHasher.ComputeHash(candidate);
        int transactAttempts = 0;

        _dynamoMock.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                transactAttempts++;
                return Task.FromException<TransactWriteItemsResponse>(
                    new TransactionCanceledException("TransactionConflict")
                    {
                        CancellationReasons =
                        [
                            new CancellationReason { Code = "None" },
                            new CancellationReason { Code = "None" },
                            new CancellationReason { Code = "TransactionConflict" }
                        ]
                    });
            });

        _dynamoMock.GetItemAsync(
                Arg.Is<GetItemRequest>(r => r.Key["PK"].S == "IDEMP#SUPPLIER#idemp-exhaust-1"),
                Arg.Any<CancellationToken>())
            .Returns(new GetItemResponse { Item = [] });

        DynamoDbSupplierRepository repo = CreateRepository();

        OrbitConflictException ex = await Assert.ThrowsAsync<OrbitConflictException>(() =>
            repo.CreateAsync(
                candidate,
                outbox,
                "idemp-exhaust-1",
                requestHash,
                CancellationToken.None));

        Assert.Equal("SUPPLIER_CREATE_CONFLICT", ex.Code);
        Assert.Equal(4, transactAttempts);
        await _dynamoMock.Received(4).TransactWriteItemsAsync(
            Arg.Any<TransactWriteItemsRequest>(),
            Arg.Any<CancellationToken>());
        await _dynamoMock.Received(4).GetItemAsync(
            Arg.Is<GetItemRequest>(r => r.Key["PK"].S == "IDEMP#SUPPLIER#idemp-exhaust-1"),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateAsync_ShouldFailClosedWithoutReplay_WhenIdempotencyRecordHasMissingOrBlankSupplierId(
        string? malformedSupplierId)
    {
        (Supplier candidate, AuditOutboxItem outbox) = CreateSamplePair();
        string requestHash = CreateSupplierRequestHasher.ComputeHash(candidate);

        _dynamoMock.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TransactionCanceledException("ConditionalCheckFailed"));

        Dictionary<string, AttributeValue> item = new()
        {
            ["PK"] = new AttributeValue { S = "IDEMP#SUPPLIER#idemp-bad-supid-1" },
            ["SK"] = new AttributeValue { S = "META" },
            ["request_hash"] = new AttributeValue { S = requestHash }
        };

        if (malformedSupplierId is not null)
        {
            item["supplier_id"] = new AttributeValue { S = malformedSupplierId };
        }

        _dynamoMock.GetItemAsync(
                Arg.Is<GetItemRequest>(r => r.Key["PK"].S == "IDEMP#SUPPLIER#idemp-bad-supid-1"),
                Arg.Any<CancellationToken>())
            .Returns(new GetItemResponse { Item = item });

        DynamoDbSupplierRepository repo = CreateRepository();

        OrbitConflictException ex = await Assert.ThrowsAsync<OrbitConflictException>(() =>
            repo.CreateAsync(
                candidate,
                outbox,
                "idemp-bad-supid-1",
                requestHash,
                CancellationToken.None));

        Assert.Equal("SUPPLIER_CREATE_CONFLICT", ex.Code);
        await _dynamoMock.DidNotReceive().GetItemAsync(
            Arg.Is<GetItemRequest>(r => r.Key["PK"].S.StartsWith("SUP#", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateAsync_ShouldFailClosedWithoutReplay_WhenIdempotencyRecordHasNullAttributeSupplierId()
    {
        (Supplier candidate, AuditOutboxItem outbox) = CreateSamplePair();
        string requestHash = CreateSupplierRequestHasher.ComputeHash(candidate);

        _dynamoMock.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TransactionCanceledException("ConditionalCheckFailed"));

        _dynamoMock.GetItemAsync(
                Arg.Is<GetItemRequest>(r => r.Key["PK"].S == "IDEMP#SUPPLIER#idemp-null-supid-1"),
                Arg.Any<CancellationToken>())
            .Returns(new GetItemResponse
            {
                Item = new Dictionary<string, AttributeValue>
                {
                    ["PK"] = new AttributeValue { S = "IDEMP#SUPPLIER#idemp-null-supid-1" },
                    ["SK"] = new AttributeValue { S = "META" },
                    ["supplier_id"] = new AttributeValue { NULL = true },
                    ["request_hash"] = new AttributeValue { S = requestHash }
                }
            });

        DynamoDbSupplierRepository repo = CreateRepository();

        OrbitConflictException ex = await Assert.ThrowsAsync<OrbitConflictException>(() =>
            repo.CreateAsync(
                candidate,
                outbox,
                "idemp-null-supid-1",
                requestHash,
                CancellationToken.None));

        Assert.Equal("SUPPLIER_CREATE_CONFLICT", ex.Code);
        await _dynamoMock.DidNotReceive().GetItemAsync(
            Arg.Is<GetItemRequest>(r => r.Key["PK"].S.StartsWith("SUP#", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TryClaimAuditOutboxAsync_ShouldReturnNull_WhenConditionalCheckFails()
    {
        (_, AuditOutboxItem outbox) = CreateSamplePair();

        _dynamoMock.UpdateItemAsync(Arg.Any<UpdateItemRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ConditionalCheckFailedException("Already claimed"));

        DynamoDbSupplierRepository repo = CreateRepository();
        DateTimeOffset now = outbox.CreatedAtUtc;

        AuditOutboxItem? claimed = await repo.TryClaimAuditOutboxAsync(
            outbox,
            "worker-1",
            now.AddSeconds(30),
            now,
            CancellationToken.None);

        Assert.Null(claimed);
    }

    [Fact]
    public async Task MoveToDeadLetterAsync_ShouldAtomicallyPutDlqAndDeleteActiveOutbox()
    {
        (_, AuditOutboxItem outbox) = CreateSamplePair();
        AuditOutboxItem claimed = outbox with { Version = 2, LeaseOwner = "worker-1" };
        TransactWriteItemsRequest? captured = null;

        _dynamoMock.TransactWriteItemsAsync(
                Arg.Do<TransactWriteItemsRequest>(r => captured = r),
                Arg.Any<CancellationToken>())
            .Returns(new TransactWriteItemsResponse());

        DynamoDbSupplierRepository repo = CreateRepository();
        await repo.MoveToDeadLetterAsync(
            claimed,
            finalRetryCount: 5,
            AuditOutboxFailureKind.RETRIES_EXHAUSTED,
            outbox.CreatedAtUtc.AddMinutes(5),
            "Service unavailable",
            CancellationToken.None);

        Assert.NotNull(captured);
        Assert.Equal(2, captured.TransactItems.Count);
        Assert.Equal("OUTBOX#AUDIT#DLQ", captured.TransactItems[0].Put.Item["PK"].S);
        Assert.Equal("DEAD_LETTER", captured.TransactItems[0].Put.Item["status"].S);
        Assert.Equal("RETRIES_EXHAUSTED", captured.TransactItems[0].Put.Item["failure_kind"].S);
        Assert.Equal("5", captured.TransactItems[0].Put.Item["retry_count"].N);
        Assert.Equal("OUTBOX#AUDIT", captured.TransactItems[1].Delete.Key["PK"].S);
    }

    [Fact]
    public async Task GetPendingAuditOutboxAsync_ShouldPaginateUntilEligibleItemsCollected()
    {
        (_, AuditOutboxItem outbox) = CreateSamplePair();
        DateTimeOffset now = outbox.CreatedAtUtc.AddSeconds(10);

        int callCount = 0;
        _dynamoMock.QueryAsync(Arg.Any<QueryRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                callCount++;
                if (callCount == 1)
                {
                    return new QueryResponse
                    {
                        Items = [],
                        LastEvaluatedKey = new Dictionary<string, AttributeValue>
                        {
                            ["PK"] = new AttributeValue { S = "OUTBOX#AUDIT" },
                            ["SK"] = new AttributeValue { S = "page1" }
                        }
                    };
                }

                return new QueryResponse
                {
                    Items =
                    [
                        new Dictionary<string, AttributeValue>
                        {
                            ["PK"] = new AttributeValue { S = "OUTBOX#AUDIT" },
                            ["SK"] = new AttributeValue { S = outbox.OutboxSk },
                            ["event_id"] = new AttributeValue { S = outbox.EventId },
                            ["correlation_id"] = new AttributeValue { S = outbox.CorrelationId },
                            ["actor_type"] = new AttributeValue { S = outbox.ActorType },
                            ["actor_id"] = new AttributeValue { S = outbox.ActorId },
                            ["source_service"] = new AttributeValue { S = outbox.SourceService },
                            ["action"] = new AttributeValue { S = outbox.Action },
                            ["resource_type"] = new AttributeValue { S = outbox.ResourceType },
                            ["resource_id"] = new AttributeValue { S = outbox.ResourceId },
                            ["payload_json"] = new AttributeValue { S = outbox.PayloadJson },
                            ["created_at_utc"] = new AttributeValue { S = outbox.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture) },
                            ["retry_count"] = new AttributeValue { N = "0" },
                            ["status"] = new AttributeValue { S = "PENDING" },
                            ["version"] = new AttributeValue { N = "1" },
                            ["next_attempt_at_utc"] = new AttributeValue { S = outbox.NextAttemptAtUtc!.Value.ToString("O", CultureInfo.InvariantCulture) }
                        }
                    ],
                    LastEvaluatedKey = []
                };
            });

        DynamoDbSupplierRepository repo = CreateRepository();
        IReadOnlyList<AuditOutboxItem> pending = await repo.GetPendingAuditOutboxAsync(5, now, CancellationToken.None);

        Assert.Equal(2, callCount);
        AuditOutboxItem item = Assert.Single(pending);
        Assert.Equal(outbox.EventId, item.EventId);
    }
}
