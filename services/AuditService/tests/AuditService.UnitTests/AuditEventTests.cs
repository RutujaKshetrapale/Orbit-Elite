using AuditService.Application.Abstractions;
using AuditService.Application.Commands;
using AuditService.Domain.Entities;
using NSubstitute;
using Orbit.BuildingBlocks.Errors;
using Xunit;

namespace AuditService.UnitTests;

public sealed class AuditEventTests
{
    [Fact]
    public void Create_ShouldComputeDeterministicPayloadHashAndNormalizeResourceType()
    {
        DateTimeOffset ts = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

        AuditEvent first = AuditEvent.Create(
            eventId: "evt_001",
            correlationId: "corr-12345678",
            actorType: AuditActorType.USER,
            actorId: "analyst-1",
            actorRole: "PROCUREMENT_ANALYST",
            sourceService: "SupplierService",
            action: "SUPPLIER_CREATED",
            resourceType: "supplier",
            resourceId: "sup_123",
            previousState: null,
            newState: "PROSPECT",
            payloadJson: "{\"supplier_id\":\"sup_123\"}",
            timestampUtc: ts);

        AuditEvent second = AuditEvent.Create(
            eventId: "evt_001",
            correlationId: "corr-12345678",
            actorType: AuditActorType.USER,
            actorId: "analyst-1",
            actorRole: "PROCUREMENT_ANALYST",
            sourceService: "SupplierService",
            action: "SUPPLIER_CREATED",
            resourceType: "SUPPLIER",
            resourceId: "sup_123",
            previousState: null,
            newState: "PROSPECT",
            payloadJson: "{\"supplier_id\":\"sup_123\"}",
            timestampUtc: ts);

        Assert.Equal("SUPPLIER", first.ResourceType);
        Assert.Equal(64, first.PayloadHash.Length);
        Assert.Equal(first.PayloadHash, second.PayloadHash);
    }
}

public sealed class RecordAuditEventHandlerTests
{
    [Fact]
    public async Task HandleAsync_ShouldThrowValidationException_WhenActorTypeInvalid()
    {
        IAuditRepository repository = Substitute.For<IAuditRepository>();
        RecordAuditEventHandler handler = new(repository, new RecordAuditEventValidator());

        RecordAuditEventCommand command = new(
            EventId: null,
            CorrelationId: "corr-12345678",
            ActorType: "INVALID_ACTOR",
            ActorId: "analyst-1",
            ActorRole: null,
            SourceService: "SupplierService",
            Action: "SUPPLIER_CREATED",
            ResourceType: "SUPPLIER",
            ResourceId: "sup_123",
            PreviousState: null,
            NewState: "PROSPECT",
            PayloadJson: null,
            TimestampUtc: null);

        await Assert.ThrowsAsync<OrbitValidationException>(() =>
            handler.HandleAsync(command, CancellationToken.None));

        await repository.DidNotReceiveWithAnyArgs().AppendAsync(default!, default);
    }

    [Fact]
    public async Task HandleAsync_ShouldAppendEvent_WhenCommandValid()
    {
        IAuditRepository repository = Substitute.For<IAuditRepository>();
        repository.AppendAsync(Arg.Any<AuditEvent>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => new AuditAppendResult(callInfo.Arg<AuditEvent>(), AlreadyExisted: false));

        RecordAuditEventHandler handler = new(repository, new RecordAuditEventValidator());

        RecordAuditEventCommand command = new(
            EventId: "evt_abc123",
            CorrelationId: "corr-12345678",
            ActorType: "USER",
            ActorId: "analyst-1",
            ActorRole: "PROCUREMENT_ANALYST",
            SourceService: "SupplierService",
            Action: "SUPPLIER_CREATED",
            ResourceType: "SUPPLIER",
            ResourceId: "sup_123",
            PreviousState: null,
            NewState: "PROSPECT",
            PayloadJson: "{\"supplier_id\":\"sup_123\"}",
            TimestampUtc: null);

        AuditAppendResult result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.False(result.AlreadyExisted);
        Assert.Equal("evt_abc123", result.Event.EventId);
        Assert.Equal("SUPPLIER_CREATED", result.Event.Action);
    }
}
