using System.Net;
using System.Net.Http.Json;
using System.Text;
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
using SupplierService.Application.Commands;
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
        private readonly object _gate = new();
        private readonly Dictionary<string, (string SupplierId, string EventId, string RequestHash)> _idempotency = new(StringComparer.Ordinal);

        public Task<CreateSupplierPersistenceResult> CreateAsync(
            Supplier supplier,
            AuditOutboxItem outboxItem,
            string? idempotencyKey,
            string? requestHash,
            CancellationToken cancellationToken)
        {
            if (owner.FailNextPersistence)
            {
                owner.FailNextPersistence = false;
                throw new OrbitDependencyUnavailableException(
                    "PERSISTENCE_UNAVAILABLE",
                    "Unable to persist supplier and audit outbox record.");
            }

            string resolvedHash = string.IsNullOrWhiteSpace(requestHash)
                ? CreateSupplierRequestHasher.ComputeHash(supplier)
                : requestHash.Trim();

            lock (_gate)
            {
                if (!string.IsNullOrWhiteSpace(idempotencyKey) &&
                    _idempotency.TryGetValue(idempotencyKey, out (string SupplierId, string EventId, string RequestHash) existingEntry))
                {
                    if (!string.Equals(existingEntry.RequestHash, resolvedHash, StringComparison.Ordinal))
                    {
                        throw new OrbitConflictException(
                            "IDEMPOTENCY_KEY_CONFLICT",
                            "The Idempotency-Key has already been used with a different supplier payload.",
                            [new ErrorDetail("Idempotency-Key", "Key already exists with a different request payload.")]);
                    }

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
                    _idempotency[idempotencyKey] = (supplier.SupplierId, outboxItem.EventId, resolvedHash);
                }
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
        client.DefaultRequestHeaders.Add(CorrelationIdHeaders.IdempotencyKeyHeader, "idemp-invalid-payload-01");
        CreateSupplierHttpRequest invalid = new("A", "INVALID", null, null, "UNKNOWN");

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/suppliers", invalid);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        ErrorResponse? error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.NotNull(error);
        Assert.Equal("VALIDATION_ERROR", error.Error.Code);
        Assert.NotNull(error.Error.Details);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    public async Task CreateSupplier_ShouldReturn422_WhenIdempotencyKeyMissingOrInvalid(string? key)
    {
        using HttpClient client = factory.CreateClient();
        if (key is not null)
        {
            client.DefaultRequestHeaders.Add(CorrelationIdHeaders.IdempotencyKeyHeader, key);
        }

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/suppliers",
            new CreateSupplierHttpRequest("Valid Supplier Co", "US", null, null, "LOW"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        ErrorResponse? error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.NotNull(error);
        Assert.Equal("VALIDATION_ERROR", error.Error.Code);
    }

    [Fact]
    public async Task CreateSupplier_ShouldReturn200Replay_WhenSameKeyAndCanonicalEquivalentJsonFormatting()
    {
        using HttpClient client = factory.CreateClient();
        string key = "idemp-api-replay-01";

        using HttpRequestMessage firstRequest = new(HttpMethod.Post, "/api/v1/suppliers")
        {
            Content = new StringContent(
                """{"legal_name":"Canonical Replay Ltd","country_code":"US","tax_id":null,"registration_number":"REG-77","risk_tier":"MEDIUM"}""",
                Encoding.UTF8,
                "application/json")
        };
        firstRequest.Headers.Add(CorrelationIdHeaders.IdempotencyKeyHeader, key);

        HttpResponseMessage firstResponse = await client.SendAsync(firstRequest);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        SupplierDto? firstSupplier = await firstResponse.Content.ReadFromJsonAsync<SupplierDto>();
        Assert.NotNull(firstSupplier);

        using HttpRequestMessage replayRequest = new(HttpMethod.Post, "/api/v1/suppliers")
        {
            Content = new StringContent(
                """
                {
                  "risk_tier": "medium",
                  "registration_number": " REG-77 ",
                  "country_code": "us",
                  "legal_name": "  Canonical Replay Ltd  "
                }
                """,
                Encoding.UTF8,
                "application/json")
        };
        replayRequest.Headers.Add(CorrelationIdHeaders.IdempotencyKeyHeader, key);

        HttpResponseMessage replayResponse = await client.SendAsync(replayRequest);
        Assert.Equal(HttpStatusCode.OK, replayResponse.StatusCode);
        Assert.Equal("IDEMPOTENT_REPLAY", replayResponse.Headers.GetValues(CorrelationIdHeaders.AuditStatusHeader).Single());
        SupplierDto? replayedSupplier = await replayResponse.Content.ReadFromJsonAsync<SupplierDto>();
        Assert.NotNull(replayedSupplier);
        Assert.Equal(firstSupplier.SupplierId, replayedSupplier.SupplierId);
        Assert.Single(factory.Suppliers, s => s.SupplierId == firstSupplier.SupplierId);
    }

    [Theory]
    [InlineData("Different Legal Name", "US", "TAX-1", "REG-1", "MEDIUM")]
    [InlineData("Base Conflict Supplier", "GB", "TAX-1", "REG-1", "MEDIUM")]
    [InlineData("Base Conflict Supplier", "US", "TAX-2", "REG-1", "MEDIUM")]
    [InlineData("Base Conflict Supplier", "US", "TAX-1", "REG-2", "MEDIUM")]
    [InlineData("Base Conflict Supplier", "US", "TAX-1", "REG-1", "HIGH")]
    public async Task CreateSupplier_ShouldReturn409_WhenIdempotencyKeyReusedWithDifferentPayload(
        string legalName,
        string countryCode,
        string? taxId,
        string? registrationNumber,
        string riskTier)
    {
        using HttpClient client = factory.CreateClient();
        string key = $"idemp-api-conflict-{Guid.NewGuid():N}";

        using HttpRequestMessage firstRequest = new(HttpMethod.Post, "/api/v1/suppliers")
        {
            Content = JsonContent.Create(new CreateSupplierHttpRequest(
                "Base Conflict Supplier",
                "US",
                "TAX-1",
                "REG-1",
                "MEDIUM"))
        };
        firstRequest.Headers.Add(CorrelationIdHeaders.IdempotencyKeyHeader, key);

        HttpResponseMessage firstResponse = await client.SendAsync(firstRequest);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        SupplierDto? original = await firstResponse.Content.ReadFromJsonAsync<SupplierDto>();
        Assert.NotNull(original);

        using HttpRequestMessage conflictingRequest = new(HttpMethod.Post, "/api/v1/suppliers")
        {
            Content = JsonContent.Create(new CreateSupplierHttpRequest(
                legalName,
                countryCode,
                taxId,
                registrationNumber,
                riskTier))
        };
        conflictingRequest.Headers.Add(CorrelationIdHeaders.IdempotencyKeyHeader, key);

        HttpResponseMessage conflictResponse = await client.SendAsync(conflictingRequest);
        Assert.Equal(HttpStatusCode.Conflict, conflictResponse.StatusCode);

        ErrorResponse? error = await conflictResponse.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.NotNull(error);
        Assert.Equal("IDEMPOTENCY_KEY_CONFLICT", error.Error.Code);
        Assert.Single(factory.Suppliers, s => s.SupplierId == original.SupplierId);
        Assert.DoesNotContain(factory.Suppliers, s =>
            s.SupplierId != original.SupplierId &&
            s.LegalName == legalName &&
            s.CountryCode == countryCode &&
            s.TaxId == taxId &&
            s.RegistrationNumber == registrationNumber);
    }

    [Fact]
    public async Task CreateSupplier_ShouldCreateIndependentSuppliers_WhenDifferentKeysUsedWithIdenticalPayloads()
    {
        using HttpClient client = factory.CreateClient();
        CreateSupplierHttpRequest payload = new("Twin Payload Corp", "CA", "CA-99", "REG-CA", "LOW");

        using HttpRequestMessage req1 = new(HttpMethod.Post, "/api/v1/suppliers")
        {
            Content = JsonContent.Create(payload)
        };
        req1.Headers.Add(CorrelationIdHeaders.IdempotencyKeyHeader, "idemp-twin-key-01");

        using HttpRequestMessage req2 = new(HttpMethod.Post, "/api/v1/suppliers")
        {
            Content = JsonContent.Create(payload)
        };
        req2.Headers.Add(CorrelationIdHeaders.IdempotencyKeyHeader, "idemp-twin-key-02");

        HttpResponseMessage resp1 = await client.SendAsync(req1);
        HttpResponseMessage resp2 = await client.SendAsync(req2);

        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);
        Assert.Equal(HttpStatusCode.Created, resp2.StatusCode);

        SupplierDto? s1 = await resp1.Content.ReadFromJsonAsync<SupplierDto>();
        SupplierDto? s2 = await resp2.Content.ReadFromJsonAsync<SupplierDto>();
        Assert.NotNull(s1);
        Assert.NotNull(s2);
        Assert.NotEqual(s1.SupplierId, s2.SupplierId);
    }

    [Fact]
    public async Task CreateSupplier_ShouldDeduplicateConcurrentSameKeySamePayloadRequests()
    {
        using HttpClient client = factory.CreateClient();
        string key = $"idemp-api-conc-same-{Guid.NewGuid():N}";
        CreateSupplierHttpRequest payload = new("Concurrent API Ltd", "DE", "DE-55", "REG-55", "LOW");

        Task<HttpResponseMessage>[] tasks = Enumerable.Range(0, 4)
            .Select(_ =>
            {
                HttpRequestMessage req = new(HttpMethod.Post, "/api/v1/suppliers")
                {
                    Content = JsonContent.Create(payload)
                };
                req.Headers.Add(CorrelationIdHeaders.IdempotencyKeyHeader, key);
                return client.SendAsync(req);
            })
            .ToArray();

        HttpResponseMessage[] responses = await Task.WhenAll(tasks);

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.OK));

        SupplierDto?[] suppliers = await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<SupplierDto>()));
        Assert.All(suppliers, s => Assert.NotNull(s));
        string expectedId = suppliers[0]!.SupplierId;
        Assert.All(suppliers, s => Assert.Equal(expectedId, s!.SupplierId));
        Assert.Single(factory.Suppliers, s => s.SupplierId == expectedId);
    }

    [Fact]
    public async Task CreateSupplier_ShouldReturn409OnConcurrentConflictingPayloads()
    {
        using HttpClient client = factory.CreateClient();
        string key = $"idemp-api-conc-conflict-{Guid.NewGuid():N}";

        using HttpRequestMessage reqA = new(HttpMethod.Post, "/api/v1/suppliers")
        {
            Content = JsonContent.Create(new CreateSupplierHttpRequest("Concurrent Alpha", "US", "TAX-A", null, "LOW"))
        };
        reqA.Headers.Add(CorrelationIdHeaders.IdempotencyKeyHeader, key);

        using HttpRequestMessage reqB = new(HttpMethod.Post, "/api/v1/suppliers")
        {
            Content = JsonContent.Create(new CreateSupplierHttpRequest("Concurrent Beta", "GB", "TAX-B", null, "HIGH"))
        };
        reqB.Headers.Add(CorrelationIdHeaders.IdempotencyKeyHeader, key);

        HttpResponseMessage[] responses = await Task.WhenAll(client.SendAsync(reqA), client.SendAsync(reqB));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        HttpResponseMessage winnerResp = responses.Single(r => r.StatusCode == HttpStatusCode.Created);
        HttpResponseMessage conflictResp = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);

        SupplierDto? winner = await winnerResp.Content.ReadFromJsonAsync<SupplierDto>();
        ErrorResponse? conflict = await conflictResp.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.NotNull(winner);
        Assert.NotNull(conflict);
        Assert.Equal("IDEMPOTENCY_KEY_CONFLICT", conflict.Error.Code);
        Assert.Single(factory.Suppliers, s => s.SupplierId == winner.SupplierId);
    }

    [Fact]
    public async Task GetSupplier_ShouldReturn404_WhenMissing()
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage response = await client.GetAsync("/api/v1/suppliers/sup_does_not_exist");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://127.0.0.1:5173")]
    [InlineData("http://localhost:3000")]
    public async Task PreflightOptions_ShouldAllowPostWithXActorIdAndRequiredHeaders_ForAllowedOrigin(string allowedOrigin)
    {
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Options, "/api/v1/suppliers");
        request.Headers.Add("Origin", allowedOrigin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add(
            "Access-Control-Request-Headers",
            "content-type, x-actor-id, idempotency-key, x-correlation-id");

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(allowedOrigin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());

        HashSet<string> allowedMethods = ParseHeaderTokens(response, "Access-Control-Allow-Methods");
        Assert.Contains("POST", allowedMethods);

        HashSet<string> allowedHeaders = ParseHeaderTokens(response, "Access-Control-Allow-Headers");
        Assert.Contains("Content-Type", allowedHeaders);
        Assert.Contains("X-Actor-Id", allowedHeaders);
        Assert.Contains(CorrelationIdHeaders.IdempotencyKeyHeader, allowedHeaders);
        Assert.Contains(CorrelationIdHeaders.HeaderName, allowedHeaders);
    }

    [Fact]
    public async Task PreflightOptions_ShouldAllowGetWithAuthorizationAndCorrelationHeaders_ForAllowedOrigin()
    {
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Options, "/api/v1/suppliers");
        request.Headers.Add("Origin", "http://localhost:5173");
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization, x-correlation-id");

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("http://localhost:5173", response.Headers.GetValues("Access-Control-Allow-Origin").Single());

        HashSet<string> allowedMethods = ParseHeaderTokens(response, "Access-Control-Allow-Methods");
        Assert.Contains("GET", allowedMethods);

        HashSet<string> allowedHeaders = ParseHeaderTokens(response, "Access-Control-Allow-Headers");
        Assert.Contains("Authorization", allowedHeaders);
        Assert.Contains(CorrelationIdHeaders.HeaderName, allowedHeaders);
    }

    [Fact]
    public async Task GetSuppliers_ShouldExposeExpectedResponseHeadersWithoutExposingXActorId_ForAllowedOrigin()
    {
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/suppliers");
        request.Headers.Add("Origin", "http://localhost:5173");

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("http://localhost:5173", response.Headers.GetValues("Access-Control-Allow-Origin").Single());

        HashSet<string> exposedHeaders = ParseHeaderTokens(response, "Access-Control-Expose-Headers");
        Assert.Contains(CorrelationIdHeaders.HeaderName, exposedHeaders);
        Assert.Contains(CorrelationIdHeaders.AuditStatusHeader, exposedHeaders);
        Assert.DoesNotContain("X-Actor-Id", exposedHeaders);
    }

    [Theory]
    [InlineData("https://evil.example.com")]
    [InlineData("http://localhost:5174")]
    public async Task PreflightOptions_ShouldNotGrantCorsAccess_ForDisallowedOrigin(string disallowedOrigin)
    {
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Options, "/api/v1/suppliers");
        request.Headers.Add("Origin", disallowedOrigin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add(
            "Access-Control-Request-Headers",
            "content-type, x-actor-id, idempotency-key, x-correlation-id");

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Methods"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Headers"));
    }

    [Fact]
    public async Task PreflightOptions_ShouldNotAllowUnconfiguredRequestHeader()
    {
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Options, "/api/v1/suppliers");
        request.Headers.Add("Origin", "http://localhost:5173");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type, x-unconfigured-header");

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        HashSet<string> allowedHeaders = ParseHeaderTokens(response, "Access-Control-Allow-Headers");
        Assert.Contains("Content-Type", allowedHeaders);
        Assert.DoesNotContain("x-unconfigured-header", allowedHeaders);
        Assert.DoesNotContain("*", allowedHeaders);
    }

    private static HashSet<string> ParseHeaderTokens(HttpResponseMessage response, string headerName)
    {
        Assert.True(
            response.Headers.TryGetValues(headerName, out IEnumerable<string>? values),
            $"Expected response header '{headerName}' to be present.");
        Assert.NotNull(values);

        return values
            .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
