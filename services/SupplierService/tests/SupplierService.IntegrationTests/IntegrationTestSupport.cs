extern alias AuditApi;

using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using AuditService.Application.Abstractions;
using AuditService.Domain.Entities;
using AuditService.Infrastructure.Persistence;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Orbit.BuildingBlocks.Contracts.Audit.V1;
using Orbit.BuildingBlocks.Correlation;
using Orbit.BuildingBlocks.DynamoDb;
using SupplierService.Infrastructure.Grpc;
using SupplierService.Infrastructure.Persistence;

namespace SupplierService.IntegrationTests.Support;

public sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
{
    private DateTimeOffset _utcNow = initialUtc.ToUniversalTime();

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan duration)
    {
        _utcNow = _utcNow.Add(duration);
    }
}

public static class DynamoDbTestEnvironment
{
    public static string GetServiceUrl()
        => Environment.GetEnvironmentVariable("ORBIT_DYNAMODB_URL")
            ?? Environment.GetEnvironmentVariable("DynamoDb__ServiceUrl")
            ?? "http://localhost:8001";
}

public sealed class IsolatedSupplierDynamoDbScope : IAsyncDisposable
{
    public string TableName { get; } = $"orbit-test-sup-{Guid.NewGuid():N}";
    public IOptions<DynamoDbOptions> Options { get; }
    public IAmazonDynamoDB Client { get; }
    public DynamoDbSupplierRepository Repository { get; }

    public IsolatedSupplierDynamoDbScope()
    {
        Options = Microsoft.Extensions.Options.Options.Create(new DynamoDbOptions
        {
            ServiceUrl = DynamoDbTestEnvironment.GetServiceUrl(),
            Region = "ap-south-1",
            TableName = TableName,
            AutoCreateTable = true
        });

        Client = DynamoDbClientFactory.Create(Options);
        Repository = new DynamoDbSupplierRepository(
            Client,
            Options,
            NullLogger<DynamoDbSupplierRepository>.Instance);
    }

    public async Task InitializeAsync()
    {
        SupplierTableInitializer initializer = new(
            Client,
            Options,
            NullLogger<SupplierTableInitializer>.Instance);

        await initializer.StartAsync(CancellationToken.None);
        await Client.DescribeTableAsync(TableName, CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Client.DeleteTableAsync(TableName, CancellationToken.None);
        }
        catch (ResourceNotFoundException)
        {
        }
        finally
        {
            Client.Dispose();
        }
    }
}

public sealed class InProcessAuditGrpcHost : WebApplicationFactory<AuditApi::Program>
{
    private readonly IAuditRepository? _customRepository;
    private readonly string? _dynamoTableName;

    public InProcessAuditGrpcHost(IAuditRepository customRepository)
    {
        _customRepository = customRepository;
    }

    public InProcessAuditGrpcHost(string dynamoTableName)
    {
        _dynamoTableName = dynamoTableName;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Local");
        builder.ConfigureServices(services =>
        {
            if (_customRepository is not null)
            {
                List<ServiceDescriptor> initializers = services
                    .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(AuditTableInitializer))
                    .ToList();
                foreach (ServiceDescriptor descriptor in initializers)
                {
                    services.Remove(descriptor);
                }

                services.RemoveAll<IAmazonDynamoDB>();
                IAmazonDynamoDB dynamoMock = Substitute.For<IAmazonDynamoDB>();
                dynamoMock.DescribeTableAsync(Arg.Any<DescribeTableRequest>(), Arg.Any<CancellationToken>())
                    .Returns(new DescribeTableResponse
                    {
                        Table = new TableDescription
                        {
                            TableName = "orbit-test-audit-mock",
                            TableStatus = TableStatus.ACTIVE
                        }
                    });
                services.AddSingleton(dynamoMock);

                services.RemoveAll<IAuditRepository>();
                services.AddSingleton<IAuditRepository>(_customRepository);
                return;
            }

            if (!string.IsNullOrWhiteSpace(_dynamoTableName))
            {
                services.Configure<DynamoDbOptions>(opts =>
                {
                    opts.ServiceUrl = DynamoDbTestEnvironment.GetServiceUrl();
                    opts.Region = "ap-south-1";
                    opts.TableName = _dynamoTableName;
                    opts.AutoCreateTable = true;
                });
            }
        });
    }

    public GrpcClientSession CreateGrpcAuditClient(
        AuditServiceOptions? options = null,
        ICorrelationIdAccessor? correlationAccessor = null)
    {
        HttpMessageHandler handler = Server.CreateHandler();
        GrpcChannel channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions
        {
            HttpHandler = handler
        });

        ICorrelationIdAccessor accessor = correlationAccessor ?? new CorrelationIdAccessor();
        CallInvoker invoker = channel.Intercept(new CorrelationIdClientInterceptor(accessor));
        AuditGrpc.AuditGrpcClient rawClient = new(invoker);

        GrpcAuditClient auditClient = new(
            rawClient,
            Microsoft.Extensions.Options.Options.Create(options ?? new AuditServiceOptions()),
            NullLogger<GrpcAuditClient>.Instance);

        return new GrpcClientSession(channel, handler, auditClient);
    }

    public sealed class GrpcClientSession(
        GrpcChannel channel,
        HttpMessageHandler handler,
        GrpcAuditClient client) : IDisposable
    {
        public GrpcAuditClient Client { get; } = client;

        public void Dispose()
        {
            channel.Dispose();
            handler.Dispose();
        }
    }
}

public sealed class ScriptedAuditRepository : IAuditRepository
{
    private readonly object _gate = new();
    private readonly List<AuditEvent> _events = [];

    public Func<AuditEvent, CancellationToken, Task<AuditAppendResult>>? OnAppend { get; set; }

    public IReadOnlyList<AuditEvent> Events
    {
        get
        {
            lock (_gate)
            {
                return _events.ToList();
            }
        }
    }

    public async Task<AuditAppendResult> AppendAsync(AuditEvent auditEvent, CancellationToken cancellationToken)
    {
        if (OnAppend is not null)
        {
            return await OnAppend(auditEvent, cancellationToken);
        }

        lock (_gate)
        {
            bool exists = _events.Any(e =>
                e.EventId == auditEvent.EventId &&
                e.TimestampUtc == auditEvent.TimestampUtc);

            if (!exists)
            {
                _events.Add(auditEvent);
            }

            return new AuditAppendResult(auditEvent, AlreadyExisted: exists);
        }
    }

    public Task<PagedAuditResult> QueryByResourceAsync(
        string resourceType,
        string resourceId,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            List<AuditEvent> items = _events
                .Where(e => e.ResourceType == resourceType && e.ResourceId == resourceId)
                .OrderByDescending(e => e.TimestampUtc)
                .Take(limit)
                .ToList();

            return Task.FromResult(new PagedAuditResult(items, null, limit));
        }
    }

    public Task<PagedAuditResult> QueryByDateBucketAsync(
        string dateBucketUtc,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            List<AuditEvent> items = _events
                .OrderByDescending(e => e.TimestampUtc)
                .Take(limit)
                .ToList();

            return Task.FromResult(new PagedAuditResult(items, null, limit));
        }
    }
}
