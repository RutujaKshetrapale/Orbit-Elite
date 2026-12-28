using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Orbit.BuildingBlocks.Correlation;
using Orbit.BuildingBlocks.Errors;
using SupplierService.Application.Abstractions;
using SupplierService.Application.Commands;
using SupplierService.Domain.Entities;
using Xunit;

namespace SupplierService.UnitTests;

public sealed class CreateSupplierHandlerTests
{
    private readonly ISupplierRepository _repository = Substitute.For<ISupplierRepository>();
    private readonly IAuditClient _auditClient = Substitute.For<IAuditClient>();
    private readonly ICorrelationIdAccessor _correlation = Substitute.For<ICorrelationIdAccessor>();

    public CreateSupplierHandlerTests()
    {
        _correlation.CorrelationId.Returns("corr-unit-test-01");
    }

    private CreateSupplierHandler CreateHandler() => new(
        _repository,
        _auditClient,
        _correlation,
        new CreateSupplierValidator(),
        NullLogger<CreateSupplierHandler>.Instance);

    [Fact]
    public async Task HandleAsync_ShouldPersistAndRecordAudit_WhenValid()
    {
        _repository.CreateAsync(Arg.Any<Supplier>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => new CreateSupplierPersistenceResult(call.Arg<Supplier>(), CreatedFromIdempotency: false));

        _auditClient.RecordAuditEventAsync(Arg.Any<AuditDispatchRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new AuditDispatchResult(true, call.Arg<AuditDispatchRequest>().EventId));

        CreateSupplierHandler handler = CreateHandler();
        CreateSupplierOutcome outcome = await handler.HandleAsync(
            new CreateSupplierCommand(
                "Acme Global Logistics Ltd",
                "in",
                "GSTIN29ABCDE1234F1Z5",
                "REG-998811",
                "MEDIUM",
                "idemp-key-0001",
                "analyst-1"),
            CancellationToken.None);

        Assert.True(outcome.Created);
        Assert.Equal("RECORDED", outcome.AuditStatus);
        Assert.Equal("IN", outcome.Supplier.CountryCode);
        Assert.Equal(SupplierStatus.PROSPECT, outcome.Supplier.OnboardingStatus);
        await _auditClient.Received(1).RecordAuditEventAsync(
            Arg.Is<AuditDispatchRequest>(r =>
                r.Action == "SUPPLIER_CREATED" &&
                r.ResourceType == "SUPPLIER" &&
                r.CorrelationId == "corr-unit-test-01"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ShouldFailWithoutCallingAudit_WhenPersistenceFails()
    {
        _repository.CreateAsync(Arg.Any<Supplier>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OrbitDependencyUnavailableException("PERSISTENCE_UNAVAILABLE", "DynamoDB Local down"));

        CreateSupplierHandler handler = CreateHandler();

        await Assert.ThrowsAsync<OrbitDependencyUnavailableException>(() =>
            handler.HandleAsync(
                new CreateSupplierCommand("Acme Corp", "US", null, null, "LOW", null, "analyst-1"),
                CancellationToken.None));

        await _auditClient.DidNotReceiveWithAnyArgs().RecordAuditEventAsync(default!, default);
    }

    [Fact]
    public async Task HandleAsync_ShouldEnqueueOutbox_WhenAuditServiceUnavailable()
    {
        _repository.CreateAsync(Arg.Any<Supplier>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => new CreateSupplierPersistenceResult(call.Arg<Supplier>(), CreatedFromIdempotency: false));

        _auditClient.RecordAuditEventAsync(Arg.Any<AuditDispatchRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new AuditDispatchResult(false, call.Arg<AuditDispatchRequest>().EventId, "Unavailable"));

        CreateSupplierHandler handler = CreateHandler();
        CreateSupplierOutcome outcome = await handler.HandleAsync(
            new CreateSupplierCommand("Acme Corp", "US", null, null, "HIGH", "idemp-key-0002", "analyst-1"),
            CancellationToken.None);

        Assert.True(outcome.Created);
        Assert.Equal("PENDING_RETRY", outcome.AuditStatus);
        await _repository.Received(1).EnqueueAuditOutboxAsync(
            Arg.Is<AuditOutboxItem>(o => o.ResourceId == outcome.Supplier.SupplierId && o.Action == "SUPPLIER_CREATED"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ShouldThrowValidationException_WhenCountryCodeInvalid()
    {
        CreateSupplierHandler handler = CreateHandler();

        await Assert.ThrowsAsync<OrbitValidationException>(() =>
            handler.HandleAsync(
                new CreateSupplierCommand("Acme Corp", "USA", null, null, "LOW", null, "analyst-1"),
                CancellationToken.None));

        await _repository.DidNotReceiveWithAnyArgs().CreateAsync(default!, default, default);
    }
}
