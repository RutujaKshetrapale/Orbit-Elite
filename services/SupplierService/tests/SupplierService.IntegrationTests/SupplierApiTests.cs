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
    public List<AuditOutboxItem> OutboxItems { get; } = [];
    public List<AuditOutboxItem> DeadLetterItems { get; } = [];
    public List<AuditDispatchRequest> RecordedAudits { get; } = [];
    public bool FailNextPersistence { get; set; }
    public Func<AuditDispatchRequest, AuditDispatchResult>? AuditResponder { get; set; }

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
            services.AddSingleton<ISupplierRepository>(new InMemorySupplierRepository(this));

            services.RemoveAll<IAuditClient>();
            services.AddSingleton<IAuditClient>(new RecordingAuditClient(this));
        });
    }

    private sealed class InMemorySupplierRepository(SupplierApiFactory owner) : ISupplierRepository
    {
        private readonly Dictionary<string, (string SupplierId, string EventId)> _idempotency = new(StringComparer.Ordinal);

        public Task<CreateSupplierPersistenceResult> CreateAsync(
            Supplier supplier,
            AuditOutboxItem outboxItem,
            string? idempotencyKey,
            CancellationToken cancellationToken)
        {
            if (owner.FailNextPersistence)
            {
                owner.FailNextPersistence = false;
                throw new OrbitDependencyUnavailableException(
                    "PERSISTENCE_UNAVAILABLE",
                    "Unable to persist supplier and audit outbox record.");
            }

            if (!string.IsNullOrWhiteSpace(idempotencyKey) &&
                _idempotency.TryGetValue(idempotencyKey, out (string SupplierId, string EventId) existingEntry))
            {
                Supplier existing = owner.Suppliers.First(s => s.SupplierId == existingEntry.SupplierId);
                return Task.FromResult(new CreateSupplierPersistenceResult(
                    existing,
                    CreatedFromIdempotency: true,
                    AuditEventId: existingEntry.EventId));
            }

            owner.Suppliers.Add(supplier);
            owner.OutboxItems.Add(outboxItem);
            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                _idempotency[idempotencyKey] = (supplier.SupplierId, outboxItem.EventId);
            }

            return Task.FromResult(new CreateSupplierPersistenceResult(
                supplier,
                CreatedFromIdempotency: false,
                AuditEventId: outboxItem.EventId));
        }

        public Task<Supplier?> GetByIdAsync(string supplierId, CancellationToken cancellationToken)
            => Task.FromResult(owner.Suppliers.FirstOrDefault(s => s.SupplierId == supplierId));

        public Task<PagedSuppliersResult> ListAsync(
            string? status,
            int limit,
            string? cursor,
            CancellationToken cancellationToken)
        {
            List<Supplier> items = owner.Suppliers
                .Where(s => status is null || s.OnboardingStatus.ToString() == status)
                .OrderByDescending(s => s.CreatedAt)
                .Take(limit)
                .ToList();

            return Task.FromResult(new PagedSuppliersResult(items, null, limit));
        }

        public Task<IReadOnlyList<AuditOutboxItem>> GetPendingAuditOutboxAsync(
            int maxItems,
            DateTimeOffset asOfUtc,
            CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<AuditOutboxItem>>(
                owner.OutboxItems.Where(o => o.NextAttemptAtUtc is null || o.NextAttemptAtUtc <= asOfUtc).Take(maxItems).ToList());

        public Task<AuditOutboxItem?> TryClaimAuditOutboxAsync(
            AuditOutboxItem item,
            string workerId,
            DateTimeOffset leaseUntilUtc,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
            => Task.FromResult<AuditOutboxItem?>(item with { Version = item.Version + 1, LeaseOwner = workerId, LeaseUntilUtc = leaseUntilUtc });

        public Task DeleteAuditOutboxAsync(AuditOutboxItem item, CancellationToken cancellationToken)
        {
            owner.OutboxItems.RemoveAll(o => o.OutboxSk == item.OutboxSk);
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
            int idx = owner.OutboxItems.FindIndex(o => o.OutboxSk == item.OutboxSk);
            if (idx >= 0)
            {
                owner.OutboxItems[idx] = owner.OutboxItems[idx] with
                {
                    RetryCount = newRetryCount,
                    NextAttemptAtUtc = nextAttemptAtUtc,
                    LastAttemptAtUtc = lastAttemptAtUtc,
                    LastError = lastError
                };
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
            owner.OutboxItems.RemoveAll(o => o.OutboxSk == item.OutboxSk);
            owner.DeadLetterItems.Add(item with
            {
                Status = AuditOutboxStatus.DEAD_LETTER,
                RetryCount = finalRetryCount,
                FailureKind = failureKind,
                LastAttemptAtUtc = failedAtUtc,
                DeadLetteredAtUtc = failedAtUtc,
                LastError = lastError
            });
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AuditOutboxItem>> GetDeadLetterAuditOutboxAsync(int maxItems, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<AuditOutboxItem>>(owner.DeadLetterItems.Take(maxItems).ToList());
    }

    private sealed class RecordingAuditClient(SupplierApiFactory owner) : IAuditClient
    {
        public Task<AuditDispatchResult> RecordAuditEventAsync(
            AuditDispatchRequest request,
            CancellationToken cancellationToken)
        {
            if (owner.AuditResponder is not null)
            {
                return Task.FromResult(owner.AuditResponder(request));
            }

            owner.RecordedAudits.Add(request);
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
        Assert.DoesNotContain(factory.OutboxItems, o => o.ResourceId == created.SupplierId);

        SupplierDto? fetched = await client.GetFromJsonAsync<SupplierDto>($"/api/v1/suppliers/{created.SupplierId}");
        Assert.NotNull(fetched);
        Assert.Equal(created.SupplierId, fetched.SupplierId);

        PagedSuppliersResponse? list = await client.GetFromJsonAsync<PagedSuppliersResponse>("/api/v1/suppliers");
        Assert.NotNull(list);
        Assert.Contains(list.Items, item => item.SupplierId == created.SupplierId);
        Assert.Contains(factory.RecordedAudits, audit => audit.ResourceId == created.SupplierId && audit.Action == "SUPPLIER_CREATED");
    }

    [Fact]
    public async Task CreateSupplier_ShouldReturn503AndAllowCleanRetry_WhenOutboxPersistenceFails()
    {
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(CorrelationIdHeaders.IdempotencyKeyHeader, "idemp-outbox-fail-01");

        CreateSupplierHttpRequest payload = new(
            "Atomic Outage Test Supplier",
            "US",
            null,
            null,
            "MEDIUM");

        factory.FailNextPersistence = true;
        HttpResponseMessage failedResponse = await client.PostAsJsonAsync("/api/v1/suppliers", payload);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failedResponse.StatusCode);

        ErrorResponse? error = await failedResponse.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.NotNull(error);
        Assert.Equal("PERSISTENCE_UNAVAILABLE", error.Error.Code);
        Assert.DoesNotContain(factory.Suppliers, s => s.LegalName == "Atomic Outage Test Supplier");

        // Retrying with the same Idempotency-Key succeeds once persistence recovers
        HttpResponseMessage retryResponse = await client.PostAsJsonAsync("/api/v1/suppliers", payload);
        Assert.Equal(HttpStatusCode.Created, retryResponse.StatusCode);
        Assert.Equal("RECORDED", retryResponse.Headers.GetValues(CorrelationIdHeaders.AuditStatusHeader).Single());
        Assert.Single(factory.Suppliers, s => s.LegalName == "Atomic Outage Test Supplier");
    }

    [Fact]
    public async Task CreateSupplier_ShouldReturnDeadLetterAuditStatus_WhenAuditServicePermanentlyRejects()
    {
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(CorrelationIdHeaders.IdempotencyKeyHeader, "idemp-perm-reject-01");

        factory.AuditResponder = req => new AuditDispatchResult(
            false,
            req.EventId,
            "InvalidArgument: rejected",
            AuditFailureKind.Permanent);

        try
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(
                "/api/v1/suppliers",
                new CreateSupplierHttpRequest("Permanent Reject Co", "DE", null, null, "HIGH"));

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal("DEAD_LETTER", response.Headers.GetValues(CorrelationIdHeaders.AuditStatusHeader).Single());
            Assert.Contains(factory.DeadLetterItems, d => d.FailureKind == AuditOutboxFailureKind.PERMANENT);
        }
        finally
        {
            factory.AuditResponder = null;
        }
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
