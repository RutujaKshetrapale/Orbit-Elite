using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using AuditService.Application.Abstractions;
using AuditService.Domain.Entities;
using AuditService.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orbit.BuildingBlocks.DynamoDb;
using Orbit.BuildingBlocks.Errors;
using Xunit;

namespace AuditService.IntegrationTests;

[Trait("Category", "DynamoDbLocal")]
public sealed class DynamoDbAuditRepositoryIntegrationTests : IAsyncLifetime
{
    private readonly string _tableName = $"orbit-test-audit-{Guid.NewGuid():N}";
    private readonly IAmazonDynamoDB _dynamoDb;
    private readonly IOptions<DynamoDbOptions> _options;
    private readonly DynamoDbAuditRepository _repository;

    public DynamoDbAuditRepositoryIntegrationTests()
    {
        string serviceUrl = Environment.GetEnvironmentVariable("ORBIT_DYNAMODB_URL")
            ?? Environment.GetEnvironmentVariable("DynamoDb__ServiceUrl")
            ?? "http://localhost:8001";

        _options = Options.Create(new DynamoDbOptions
        {
            ServiceUrl = serviceUrl,
            Region = "ap-south-1",
            TableName = _tableName,
            AutoCreateTable = true
        });

        _dynamoDb = DynamoDbClientFactory.Create(_options);
        _repository = new DynamoDbAuditRepository(
            _dynamoDb,
            _options,
            NullLogger<DynamoDbAuditRepository>.Instance);
    }

    public async Task InitializeAsync()
    {
        AuditTableInitializer initializer = new(
            _dynamoDb,
            _options,
            NullLogger<AuditTableInitializer>.Instance);

        await initializer.StartAsync(CancellationToken.None);

        DescribeTableResponse described = await _dynamoDb.DescribeTableAsync(_tableName, CancellationToken.None);
        Assert.Equal(TableStatus.ACTIVE, described.Table.TableStatus);
    }

    public async Task DisposeAsync()
    {
        try
        {
            await _dynamoDb.DeleteTableAsync(_tableName, CancellationToken.None);
        }
        catch (ResourceNotFoundException)
        {
        }
        finally
        {
            _dynamoDb.Dispose();
        }
    }

    [Fact]
    public async Task AppendAsync_ShouldPersistAppendOnlyEventsAndQueryByResourceWithCursorPagination()
    {
        DateTimeOffset t0 = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);

        AuditEvent older = AuditEvent.Create(
            eventId: "evt_aud_1",
            correlationId: "corr-aud-1",
            actorType: AuditActorType.USER,
            actorId: "analyst-1",
            actorRole: "PROCUREMENT_ANALYST",
            sourceService: "SupplierService",
            action: "SUPPLIER_CREATED",
            resourceType: "supplier",
            resourceId: "sup_iso_1",
            previousState: null,
            newState: "PROSPECT",
            payloadJson: "{\"step\":1}",
            timestampUtc: t0);

        AuditEvent newer = AuditEvent.Create(
            eventId: "evt_aud_2",
            correlationId: "corr-aud-2",
            actorType: AuditActorType.SYSTEM,
            actorId: "relay-1",
            actorRole: null,
            sourceService: "SupplierService",
            action: "SUPPLIER_VERIFIED",
            resourceType: "SUPPLIER",
            resourceId: "sup_iso_1",
            previousState: "PROSPECT",
            newState: "UNDER_REVIEW",
            payloadJson: "{\"step\":2}",
            timestampUtc: t0.AddSeconds(5));

        AuditAppendResult firstAppend = await _repository.AppendAsync(older, CancellationToken.None);
        AuditAppendResult secondAppend = await _repository.AppendAsync(newer, CancellationToken.None);

        Assert.False(firstAppend.AlreadyExisted);
        Assert.False(secondAppend.AlreadyExisted);

        PagedAuditResult page1 = await _repository.QueryByResourceAsync(
            "SUPPLIER",
            "sup_iso_1",
            limit: 1,
            cursor: null,
            CancellationToken.None);

        AuditEvent page1Item = Assert.Single(page1.Items);
        Assert.Equal("evt_aud_2", page1Item.EventId);
        Assert.Equal("SUPPLIER_VERIFIED", page1Item.Action);
        Assert.NotNull(page1.NextCursor);

        PagedAuditResult page2 = await _repository.QueryByResourceAsync(
            "SUPPLIER",
            "sup_iso_1",
            limit: 1,
            cursor: page1.NextCursor,
            CancellationToken.None);

        AuditEvent page2Item = Assert.Single(page2.Items);
        Assert.Equal("evt_aud_1", page2Item.EventId);

        if (page2.NextCursor is not null)
        {
            PagedAuditResult page3 = await _repository.QueryByResourceAsync(
                "SUPPLIER",
                "sup_iso_1",
                limit: 1,
                cursor: page2.NextCursor,
                CancellationToken.None);

            Assert.Empty(page3.Items);
            Assert.Null(page3.NextCursor);
        }
    }

    [Fact]
    public async Task AppendAsync_ShouldTreatDuplicateEventIdAndTimestampAsIdempotent()
    {
        DateTimeOffset ts = new(2026, 12, 29, 11, 0, 0, TimeSpan.Zero);

        AuditEvent auditEvent = AuditEvent.Create(
            eventId: "evt_dup_dynamo_1",
            correlationId: "corr-dup-1",
            actorType: AuditActorType.USER,
            actorId: "analyst-1",
            actorRole: "PROCUREMENT_ANALYST",
            sourceService: "SupplierService",
            action: "SUPPLIER_CREATED",
            resourceType: "SUPPLIER",
            resourceId: "sup_dup_1",
            previousState: null,
            newState: "PROSPECT",
            payloadJson: "{\"supplier_id\":\"sup_dup_1\"}",
            timestampUtc: ts);

        AuditAppendResult first = await _repository.AppendAsync(auditEvent, CancellationToken.None);
        AuditAppendResult duplicate = await _repository.AppendAsync(auditEvent, CancellationToken.None);

        Assert.False(first.AlreadyExisted);
        Assert.True(duplicate.AlreadyExisted);

        PagedAuditResult stored = await _repository.QueryByResourceAsync(
            "SUPPLIER",
            "sup_dup_1",
            limit: 10,
            cursor: null,
            CancellationToken.None);

        AuditEvent onlyItem = Assert.Single(stored.Items);
        Assert.Equal("evt_dup_dynamo_1", onlyItem.EventId);
        Assert.Equal(auditEvent.PayloadHash, onlyItem.PayloadHash);
    }

    [Fact]
    public async Task QueryByDateBucketAsync_ShouldQueryByDateGsiAndRejectMalformedCursor()
    {
        DateTimeOffset ts = new(2026, 12, 29, 14, 30, 0, TimeSpan.Zero);

        AuditEvent evt = AuditEvent.Create(
            eventId: "evt_date_1",
            correlationId: "corr-date-1",
            actorType: AuditActorType.USER,
            actorId: "analyst-2",
            actorRole: "COMPLIANCE_REVIEWER",
            sourceService: "SupplierService",
            action: "SUPPLIER_CREATED",
            resourceType: "SUPPLIER",
            resourceId: "sup_date_1",
            previousState: null,
            newState: "PROSPECT",
            payloadJson: "{}",
            timestampUtc: ts);

        await _repository.AppendAsync(evt, CancellationToken.None);

        PagedAuditResult byDate = await _repository.QueryByDateBucketAsync(
            "2026-12-29",
            limit: 10,
            cursor: null,
            CancellationToken.None);

        AuditEvent found = Assert.Single(byDate.Items);
        Assert.Equal("evt_date_1", found.EventId);
        Assert.Equal("COMPLIANCE_REVIEWER", found.ActorRole);

        await Assert.ThrowsAsync<OrbitBadRequestException>(() =>
            _repository.QueryByDateBucketAsync("2026-12-29", 10, "not-valid-base64!", CancellationToken.None));
    }
}
