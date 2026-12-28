using System.Net;
using System.Net.Http.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Orbit.BuildingBlocks.Correlation;
using Orbit.BuildingBlocks.Errors;
using SupplierService.Api.Contracts;
using SupplierService.Application.Abstractions;
using SupplierService.Domain.Entities;
using SupplierService.Infrastructure.BackgroundServices;
using Xunit;

namespace SupplierService.IntegrationTests;

public sealed class SupplierApiFactory : WebApplicationFactory<Program>
{
    public List<Supplier> Suppliers { get; } = [];
    public List<AuditDispatchRequest> RecordedAudits { get; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Local");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAmazonDynamoDB>();
            IAmazonDynamoDB dynamoMock = Substitute.For<IAmazonDynamoDB>();
            dynamoMock.ListTablesAsync(Arg.Any<CancellationToken>())
                .Returns(new ListTablesResponse { TableNames = ["orbit-local-suppliers"] });
            dynamoMock.DescribeTableAsync(Arg.Any<DescribeTableRequest>(), Arg.Any<CancellationToken>())
                .Returns(new DescribeTableResponse
                {
                    Table = new TableDescription
                    {
                        TableName = "orbit-local-suppliers",
                        TableStatus = TableStatus.ACTIVE
                    }
                });
            services.AddSingleton(dynamoMock);

            // Prevent background outbox polling against mocked repository in test host.
            List<ServiceDescriptor> hosted = services
                .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(AuditOutboxRelayService))
                .ToList();
            foreach (ServiceDescriptor descriptor in hosted)
            {
                services.Remove(descriptor);
            }

            services.RemoveAll<ISupplierRepository>();
            services.AddSingleton<ISupplierRepository>(new InMemorySupplierRepository(Suppliers));

            services.RemoveAll<IAuditClient>();
            services.AddSingleton<IAuditClient>(new RecordingAuditClient(RecordedAudits));
        });
    }

    private sealed class InMemorySupplierRepository(List<Supplier> store) : ISupplierRepository
    {
        private readonly Dictionary<string, string> _idempotency = new(StringComparer.Ordinal);

        public Task<CreateSupplierPersistenceResult> CreateAsync(
            Supplier supplier,
            string? idempotencyKey,
            CancellationToken cancellationToken)
        {
            if (!string.IsNullOrWhiteSpace(idempotencyKey) && _idempotency.TryGetValue(idempotencyKey, out string? existingId))
            {
                Supplier existing = store.First(s => s.SupplierId == existingId);
                return Task.FromResult(new CreateSupplierPersistenceResult(existing, CreatedFromIdempotency: true));
            }

            store.Add(supplier);
            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                _idempotency[idempotencyKey] = supplier.SupplierId;
            }

            return Task.FromResult(new CreateSupplierPersistenceResult(supplier, CreatedFromIdempotency: false));
        }

        public Task<Supplier?> GetByIdAsync(string supplierId, CancellationToken cancellationToken)
            => Task.FromResult(store.FirstOrDefault(s => s.SupplierId == supplierId));

        public Task<PagedSuppliersResult> ListAsync(
            string? status,
            int limit,
            string? cursor,
            CancellationToken cancellationToken)
        {
            List<Supplier> items = store
                .Where(s => status is null || s.OnboardingStatus.ToString() == status)
                .OrderByDescending(s => s.CreatedAt)
                .Take(limit)
                .ToList();

            return Task.FromResult(new PagedSuppliersResult(items, null, limit));
        }

        public Task EnqueueAuditOutboxAsync(AuditOutboxItem item, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyList<AuditOutboxItem>> GetPendingAuditOutboxAsync(int maxItems, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<AuditOutboxItem>>([]);
        public Task DeleteAuditOutboxAsync(string outboxSk, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RecordingAuditClient(List<AuditDispatchRequest> audits) : IAuditClient
    {
        public Task<AuditDispatchResult> RecordAuditEventAsync(
            AuditDispatchRequest request,
            CancellationToken cancellationToken)
        {
            audits.Add(request);
            return Task.FromResult(new AuditDispatchResult(true, request.EventId));
        }
    }
}

public sealed class SupplierApiTests(SupplierApiFactory factory) : IClassFixture<SupplierApiFactory>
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
    public async Task CreateGetAndListSupplier_ShouldPersistAndRecordAudit()
    {
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(CorrelationIdHeaders.HeaderName, "corr-sup-int-01");
        client.DefaultRequestHeaders.Add(CorrelationIdHeaders.IdempotencyKeyHeader, "idemp-sup-int-001");

        CreateSupplierHttpRequest payload = new(
            "Nordic Precision Components AB",
            "SE",
            "SE556012345601",
            "556012-3456",
            "LOW");

        HttpResponseMessage createResponse = await client.PostAsJsonAsync("/api/v1/suppliers", payload);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.Equal("corr-sup-int-01", createResponse.Headers.GetValues(CorrelationIdHeaders.HeaderName).Single());
        Assert.Equal("RECORDED", createResponse.Headers.GetValues(CorrelationIdHeaders.AuditStatusHeader).Single());

        SupplierDto? created = await createResponse.Content.ReadFromJsonAsync<SupplierDto>();
        Assert.NotNull(created);
        Assert.Equal("Nordic Precision Components AB", created.LegalName);
        Assert.Equal("SE", created.CountryCode);
        Assert.Equal("PROSPECT", created.OnboardingStatus);

        SupplierDto? fetched = await client.GetFromJsonAsync<SupplierDto>($"/api/v1/suppliers/{created.SupplierId}");
        Assert.NotNull(fetched);
        Assert.Equal(created.SupplierId, fetched.SupplierId);

        PagedSuppliersResponse? list = await client.GetFromJsonAsync<PagedSuppliersResponse>("/api/v1/suppliers");
        Assert.NotNull(list);
        Assert.Contains(list.Items, item => item.SupplierId == created.SupplierId);
        Assert.Contains(factory.RecordedAudits, audit => audit.ResourceId == created.SupplierId && audit.Action == "SUPPLIER_CREATED");
    }

    [Fact]
    public async Task CreateSupplier_ShouldReturn422_WhenPayloadInvalid()
    {
        using HttpClient client = factory.CreateClient();
        CreateSupplierHttpRequest invalid = new("A", "INVALID", null, null, "UNKNOWN");

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/suppliers", invalid);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        ErrorResponse? error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.NotNull(error);
        Assert.Equal("VALIDATION_ERROR", error.Error.Code);
        Assert.NotNull(error.Error.Details);
    }

    [Fact]
    public async Task GetSupplier_ShouldReturn404_WhenMissing()
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage response = await client.GetAsync("/api/v1/suppliers/sup_does_not_exist");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
