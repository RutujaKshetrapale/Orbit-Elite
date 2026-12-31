using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Orbit.BuildingBlocks.Correlation;
using Orbit.BuildingBlocks.Errors;
using SupplierService.Application.Abstractions;
using SupplierService.Application.Commands;
using SupplierService.Domain.Entities;
using SupplierService.UnitTests.TestDoubles;
using Xunit;

namespace SupplierService.UnitTests;

public sealed class CreateSupplierHandlerTests
{
    private readonly ISupplierRepository _repository = Substitute.For<ISupplierRepository>();
    private readonly IAuditClient _auditClient = Substitute.For<IAuditClient>();
    private readonly ICorrelationIdAccessor _correlation = Substitute.For<ICorrelationIdAccessor>();
    private readonly ManualTimeProvider _timeProvider = new(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));
    private readonly IOptions<AuditOutboxOptions> _outboxOptions = Options.Create(new AuditOutboxOptions());

    public CreateSupplierHandlerTests()
    {
        _correlation.CorrelationId.Returns("corr-unit-test-01");
    }

    private CreateSupplierHandler CreateHandler() => new(
        _repository,
        _auditClient,
        _correlation,
        new CreateSupplierValidator(),
        _outboxOptions,
        _timeProvider,
        NullLogger<CreateSupplierHandler>.Instance);

    [Fact]
    public async Task HandleAsync_ShouldPersistAtomicallyAndRecordAudit_WhenValid()
    {
        _repository.CreateAsync(
                Arg.Any<Supplier>(),
                Arg.Any<AuditOutboxItem>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new CreateSupplierPersistenceResult(
                call.Arg<Supplier>(),
                CreatedFromIdempotency: false,
                AuditEventId: call.Arg<AuditOutboxItem>().EventId));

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

        await _repository.Received(1).CreateAsync(
            Arg.Is<Supplier>(s => s.SupplierId == outcome.Supplier.SupplierId),
            Arg.Is<AuditOutboxItem>(o =>
                o.ResourceId == outcome.Supplier.SupplierId &&
                o.Status == AuditOutboxStatus.PENDING &&
                o.RetryCount == 0),
            "idemp-key-0001",
            CreateSupplierRequestHasher.ComputeHash(outcome.Supplier),
            Arg.Any<CancellationToken>());

        await _auditClient.Received(1).RecordAuditEventAsync(
            Arg.Is<AuditDispatchRequest>(r =>
                r.Action == "SUPPLIER_CREATED" &&
                r.ResourceType == "SUPPLIER" &&
                r.CorrelationId == "corr-unit-test-01"),
            Arg.Any<CancellationToken>());

        await _repository.Received(1).DeleteAuditOutboxAsync(
            Arg.Is<AuditOutboxItem>(o => o.ResourceId == outcome.Supplier.SupplierId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ShouldFailWithoutCallingAudit_WhenPersistenceFails()
    {
        _repository.CreateAsync(
                Arg.Any<Supplier>(),
                Arg.Any<AuditOutboxItem>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new OrbitDependencyUnavailableException("PERSISTENCE_UNAVAILABLE", "DynamoDB Local down"));

        CreateSupplierHandler handler = CreateHandler();

        await Assert.ThrowsAsync<OrbitDependencyUnavailableException>(() =>
            handler.HandleAsync(
                new CreateSupplierCommand("Acme Corp", "US", null, null, "LOW", "idemp-fail-01", "analyst-1"),
                CancellationToken.None));

        await _auditClient.DidNotReceiveWithAnyArgs().RecordAuditEventAsync(default!, default);
    }

    [Fact]
    public async Task HandleAsync_ShouldKeepDurableOutboxAndScheduleRetry_WhenAuditServiceTransientlyUnavailable()
    {
        _repository.CreateAsync(
                Arg.Any<Supplier>(),
                Arg.Any<AuditOutboxItem>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new CreateSupplierPersistenceResult(
                call.Arg<Supplier>(),
                CreatedFromIdempotency: false,
                AuditEventId: call.Arg<AuditOutboxItem>().EventId));

        _auditClient.RecordAuditEventAsync(Arg.Any<AuditDispatchRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new AuditDispatchResult(
                false,
                call.Arg<AuditDispatchRequest>().EventId,
                "Unavailable",
                AuditFailureKind.Transient));

        CreateSupplierHandler handler = CreateHandler();
        CreateSupplierOutcome outcome = await handler.HandleAsync(
            new CreateSupplierCommand("Acme Corp", "US", null, null, "HIGH", "idemp-key-0002", "analyst-1"),
            CancellationToken.None);

        Assert.True(outcome.Created);
        Assert.Equal("PENDING_RETRY", outcome.AuditStatus);

        await _repository.DidNotReceiveWithAnyArgs().DeleteAuditOutboxAsync(default!, default);
        await _repository.Received(1).RescheduleAuditOutboxAsync(
            Arg.Is<AuditOutboxItem>(o => o.ResourceId == outcome.Supplier.SupplierId),
            0,
            _timeProvider.GetUtcNow().AddSeconds(5),
            _timeProvider.GetUtcNow(),
            "Unavailable",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ShouldMoveOutboxToDeadLetter_WhenAuditServicePermanentlyRejects()
    {
        _repository.CreateAsync(
                Arg.Any<Supplier>(),
                Arg.Any<AuditOutboxItem>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new CreateSupplierPersistenceResult(
                call.Arg<Supplier>(),
                CreatedFromIdempotency: false,
                AuditEventId: call.Arg<AuditOutboxItem>().EventId));

        _auditClient.RecordAuditEventAsync(Arg.Any<AuditDispatchRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new AuditDispatchResult(
                false,
                call.Arg<AuditDispatchRequest>().EventId,
                "InvalidArgument: invalid payload",
                AuditFailureKind.Permanent));

        CreateSupplierHandler handler = CreateHandler();
        CreateSupplierOutcome outcome = await handler.HandleAsync(
            new CreateSupplierCommand("Acme Corp", "US", null, null, "HIGH", "idemp-key-0003", "analyst-1"),
            CancellationToken.None);

        Assert.True(outcome.Created);
        Assert.Equal("DEAD_LETTER", outcome.AuditStatus);

        await _repository.Received(1).MoveToDeadLetterAsync(
            Arg.Is<AuditOutboxItem>(o => o.ResourceId == outcome.Supplier.SupplierId),
            0,
            AuditOutboxFailureKind.PERMANENT,
            _timeProvider.GetUtcNow(),
            "InvalidArgument: invalid payload",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ShouldReturnIdempotentReplayWithoutDispatchingAudit_WhenKeyAlreadyExists()
    {
        Supplier existing = Supplier.Create("Existing Supplier", "US", null, null, RiskTier.LOW, _timeProvider.GetUtcNow());

        _repository.CreateAsync(
                Arg.Any<Supplier>(),
                Arg.Any<AuditOutboxItem>(),
                "idemp-replay-01",
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(new CreateSupplierPersistenceResult(
                existing,
                CreatedFromIdempotency: true,
                AuditEventId: "evt_existing_1"));

        CreateSupplierHandler handler = CreateHandler();
        CreateSupplierOutcome outcome = await handler.HandleAsync(
            new CreateSupplierCommand("Existing Supplier", "US", null, null, "LOW", "idemp-replay-01", "analyst-1"),
            CancellationToken.None);

        Assert.False(outcome.Created);
        Assert.Equal("IDEMPOTENT_REPLAY", outcome.AuditStatus);
        Assert.Equal("evt_existing_1", outcome.AuditEventId);
        Assert.Equal(existing.SupplierId, outcome.Supplier.SupplierId);

        await _auditClient.DidNotReceiveWithAnyArgs().RecordAuditEventAsync(default!, default);
    }

    [Fact]
    public async Task HandleAsync_ShouldThrowValidationException_WhenCountryCodeInvalid()
    {
        CreateSupplierHandler handler = CreateHandler();

        await Assert.ThrowsAsync<OrbitValidationException>(() =>
            handler.HandleAsync(
                new CreateSupplierCommand("Acme Corp", "USA", null, null, "LOW", "idemp-country-01", "analyst-1"),
                CancellationToken.None));

        await _repository.DidNotReceiveWithAnyArgs().CreateAsync(default!, default!, default, default, default);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("short")]
    public async Task HandleAsync_ShouldThrowValidationException_WhenIdempotencyKeyMissingOrTooShort(string? key)
    {
        CreateSupplierHandler handler = CreateHandler();

        await Assert.ThrowsAsync<OrbitValidationException>(() =>
            handler.HandleAsync(
                new CreateSupplierCommand("Acme Corp", "US", null, null, "LOW", key, "analyst-1"),
                CancellationToken.None));

        await _repository.DidNotReceiveWithAnyArgs().CreateAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task HandleAsync_ShouldThrowValidationException_WhenIdempotencyKeyExceedsMaxLength()
    {
        CreateSupplierHandler handler = CreateHandler();
        string tooLong = new('k', 129);

        await Assert.ThrowsAsync<OrbitValidationException>(() =>
            handler.HandleAsync(
                new CreateSupplierCommand("Acme Corp", "US", null, null, "LOW", tooLong, "analyst-1"),
                CancellationToken.None));

        await _repository.DidNotReceiveWithAnyArgs().CreateAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task HandleAsync_ShouldPropagateConflictWithoutDispatchingAudit_WhenIdempotencyKeyConflicts()
    {
        _repository.CreateAsync(
                Arg.Any<Supplier>(),
                Arg.Any<AuditOutboxItem>(),
                "idemp-conflict-01",
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new OrbitConflictException("IDEMPOTENCY_KEY_CONFLICT", "Different payload."));

        CreateSupplierHandler handler = CreateHandler();

        OrbitConflictException ex = await Assert.ThrowsAsync<OrbitConflictException>(() =>
            handler.HandleAsync(
                new CreateSupplierCommand("Other Corp", "US", null, null, "HIGH", "idemp-conflict-01", "analyst-1"),
                CancellationToken.None));

        Assert.Equal("IDEMPOTENCY_KEY_CONFLICT", ex.Code);
        await _auditClient.DidNotReceiveWithAnyArgs().RecordAuditEventAsync(default!, default);
    }

    [Fact]
    public async Task HandleAsync_ShouldCreateIndependentSuppliers_WhenDifferentKeysUsedForIdenticalPayloads()
    {
        _repository.CreateAsync(
                Arg.Any<Supplier>(),
                Arg.Any<AuditOutboxItem>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new CreateSupplierPersistenceResult(
                call.Arg<Supplier>(),
                CreatedFromIdempotency: false,
                AuditEventId: call.Arg<AuditOutboxItem>().EventId));

        _auditClient.RecordAuditEventAsync(Arg.Any<AuditDispatchRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new AuditDispatchResult(true, call.Arg<AuditDispatchRequest>().EventId));

        CreateSupplierHandler handler = CreateHandler();

        CreateSupplierOutcome first = await handler.HandleAsync(
            new CreateSupplierCommand("Acme Corp", "US", "TAX-1", "REG-1", "MEDIUM", "idemp-diff-01", "analyst-1"),
            CancellationToken.None);

        CreateSupplierOutcome second = await handler.HandleAsync(
            new CreateSupplierCommand("Acme Corp", "US", "TAX-1", "REG-1", "MEDIUM", "idemp-diff-02", "analyst-1"),
            CancellationToken.None);

        Assert.True(first.Created);
        Assert.True(second.Created);
        Assert.NotEqual(first.Supplier.SupplierId, second.Supplier.SupplierId);
    }

    [Fact]
    public void RequestHasher_ShouldBeCanonicalAcrossNormalizationAndDistinctAcrossAllFields()
    {
        DateTimeOffset ts = _timeProvider.GetUtcNow();
        Supplier canonicalA = Supplier.Create("  Acme Corp ", "us", "  ", null, RiskTier.LOW, ts);
        Supplier canonicalB = Supplier.Create("Acme Corp", "US", null, "", RiskTier.LOW, ts.AddMinutes(5));

        string hashA = CreateSupplierRequestHasher.ComputeHash(canonicalA);
        string hashB = CreateSupplierRequestHasher.ComputeHash(canonicalB);

        Assert.Equal(64, hashA.Length);
        Assert.Equal(hashA, hashB);

        Assert.NotEqual(hashA, CreateSupplierRequestHasher.ComputeHash(
            Supplier.Create("Acme Holdings", "US", null, null, RiskTier.LOW, ts)));
        Assert.NotEqual(hashA, CreateSupplierRequestHasher.ComputeHash(
            Supplier.Create("Acme Corp", "GB", null, null, RiskTier.LOW, ts)));
        Assert.NotEqual(hashA, CreateSupplierRequestHasher.ComputeHash(
            Supplier.Create("Acme Corp", "US", "TAX-9", null, RiskTier.LOW, ts)));
        Assert.NotEqual(hashA, CreateSupplierRequestHasher.ComputeHash(
            Supplier.Create("Acme Corp", "US", null, "REG-9", RiskTier.LOW, ts)));
        Assert.NotEqual(hashA, CreateSupplierRequestHasher.ComputeHash(
            Supplier.Create("Acme Corp", "US", null, null, RiskTier.HIGH, ts)));
    }
}
