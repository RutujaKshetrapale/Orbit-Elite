using System.Net;
using System.Net.Http.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using AuditService.Api.Contracts;
using AuditService.Application.Abstractions;
using AuditService.Domain.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Orbit.BuildingBlocks.Correlation;
using Xunit;

namespace AuditService.IntegrationTests;

public sealed class AuditApiFactory : WebApplicationFactory<Program>
{
    public List<AuditEvent> Store { get; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Local");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAmazonDynamoDB>();
            IAmazonDynamoDB dynamoMock = Substitute.For<IAmazonDynamoDB>();
            dynamoMock.ListTablesAsync(Arg.Any<CancellationToken>())
                .Returns(new ListTablesResponse { TableNames = ["orbit-local-audit-events"] });
            dynamoMock.DescribeTableAsync(Arg.Any<DescribeTableRequest>(), Arg.Any<CancellationToken>())
                .Returns(new DescribeTableResponse
                {
                    Table = new TableDescription
                    {
                        TableName = "orbit-local-audit-events",
                        TableStatus = TableStatus.ACTIVE
                    }
                });
            services.AddSingleton(dynamoMock);

            services.RemoveAll<IAuditRepository>();
            services.AddSingleton<IAuditRepository>(new InMemoryAuditRepository(Store));
        });
    }

    private sealed class InMemoryAuditRepository(List<AuditEvent> store) : IAuditRepository
    {
        public Task<AuditAppendResult> AppendAsync(AuditEvent auditEvent, CancellationToken cancellationToken)
        {
            bool exists = store.Any(e => e.EventId == auditEvent.EventId);
            if (!exists)
            {
                store.Add(auditEvent);
            }

            return Task.FromResult(new AuditAppendResult(auditEvent, exists));
        }

        public Task<PagedAuditResult> QueryByResourceAsync(
            string resourceType,
            string resourceId,
            int limit,
            string? cursor,
            CancellationToken cancellationToken)
        {
            List<AuditEvent> items = store
                .Where(e => e.ResourceType == resourceType && e.ResourceId == resourceId)
                .OrderByDescending(e => e.TimestampUtc)
                .Take(limit)
                .ToList();

            return Task.FromResult(new PagedAuditResult(items, null, limit));
        }

        public Task<PagedAuditResult> QueryByDateBucketAsync(
            string dateBucketUtc,
            int limit,
            string? cursor,
            CancellationToken cancellationToken)
        {
            List<AuditEvent> items = store
                .OrderByDescending(e => e.TimestampUtc)
                .Take(limit)
                .ToList();

            return Task.FromResult(new PagedAuditResult(items, null, limit));
        }
    }
}

public sealed class AuditApiTests(AuditApiFactory factory) : IClassFixture<AuditApiFactory>
{
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    [InlineData("/api/v1/health")]
    public async Task HealthEndpoints_ShouldReturnOk(string path)
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task PostAndGetAuditEvents_ShouldPersistAndEchoCorrelationId()
    {
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(CorrelationIdHeaders.HeaderName, "corr-audit-test-01");

        RecordAuditEventHttpRequest request = new(
            EventId: "evt_integration_1",
            ActorType: "USER",
            ActorId: "analyst-1",
            ActorRole: "PROCUREMENT_ANALYST",
            SourceService: "SupplierService",
            Action: "SUPPLIER_CREATED",
            ResourceType: "SUPPLIER",
            ResourceId: "sup_integration_1",
            PreviousState: null,
            NewState: "PROSPECT",
            PayloadJson: "{\"supplier_id\":\"sup_integration_1\"}");

        HttpResponseMessage postResponse = await client.PostAsJsonAsync("/api/v1/audit-events", request);
        Assert.Equal(HttpStatusCode.Created, postResponse.StatusCode);
        Assert.Equal("corr-audit-test-01", postResponse.Headers.GetValues(CorrelationIdHeaders.HeaderName).Single());

        PagedAuditResponse? query = await client.GetFromJsonAsync<PagedAuditResponse>(
            "/api/v1/audit-events?resource_type=SUPPLIER&resource_id=sup_integration_1");

        Assert.NotNull(query);
        Assert.Single(query.Items);
        Assert.Equal("evt_integration_1", query.Items[0].EventId);
        Assert.Equal("SUPPLIER_CREATED", query.Items[0].Action);
    }
}
