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
        TransactWriteItemsRequest? captured = null;

        _dynamoMock.TransactWriteItemsAsync(
                Arg.Do<TransactWriteItemsRequest>(r => captured = r),
                Arg.Any<CancellationToken>())
            .Returns(new TransactWriteItemsResponse());

        DynamoDbSupplierRepository repo = CreateRepository();
        CreateSupplierPersistenceResult result = await repo.CreateAsync(supplier, outbox, "idemp-repo-1", CancellationToken.None);

        Assert.False(result.CreatedFromIdempotency);
        Assert.Equal("evt_repo_1", result.AuditEventId);
        Assert.NotNull(captured);
        Assert.Equal(3, captured.TransactItems.Count);
        Assert.Contains(captured.TransactItems, t => t.Put.Item["PK"].S == $"SUP#{supplier.SupplierId}");
        Assert.Contains(captured.TransactItems, t => t.Put.Item["PK"].S == "OUTBOX#AUDIT");
        Assert.Contains(captured.TransactItems, t => t.Put.Item["PK"].S == "IDEMP#SUPPLIER#idemp-repo-1");
    }

    [Fact]
    public async Task CreateAsync_ShouldThrowDependencyUnavailable_WhenAtomicTransactionFails()
    {
        (Supplier supplier, AuditOutboxItem outbox) = CreateSamplePair();

        _dynamoMock.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new AmazonDynamoDBException("ProvisionedThroughputExceeded"));

        DynamoDbSupplierRepository repo = CreateRepository();

        await Assert.ThrowsAsync<OrbitDependencyUnavailableException>(() =>
            repo.CreateAsync(supplier, outbox, "idemp-fail-1", CancellationToken.None));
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
