using AuditService.Application.Abstractions;
using AuditService.Domain.Entities;
using FluentValidation;
using FluentValidation.Results;
using Orbit.BuildingBlocks.Errors;

namespace AuditService.Application.Commands;

public sealed record RecordAuditEventCommand(
    string? EventId,
    string CorrelationId,
    string ActorType,
    string ActorId,
    string? ActorRole,
    string SourceService,
    string Action,
    string ResourceType,
    string ResourceId,
    string? PreviousState,
    string? NewState,
    string? PayloadJson,
    DateTimeOffset? TimestampUtc);

public sealed class RecordAuditEventValidator : AbstractValidator<RecordAuditEventCommand>
{
    public RecordAuditEventValidator()
    {
        RuleFor(x => x.CorrelationId).NotEmpty().MaximumLength(64);
        RuleFor(x => x.ActorType)
            .NotEmpty()
            .Must(value => Enum.TryParse<AuditActorType>(value, ignoreCase: true, out _))
            .WithMessage("ActorType must be one of USER, SYSTEM, AGENT, POLICY_ENGINE, EVENT_INTEGRATION.");
        RuleFor(x => x.ActorId).NotEmpty().MaximumLength(128);
        RuleFor(x => x.SourceService).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Action).NotEmpty().MaximumLength(128);
        RuleFor(x => x.ResourceType).NotEmpty().MaximumLength(64);
        RuleFor(x => x.ResourceId).NotEmpty().MaximumLength(128);
    }
}

public sealed class RecordAuditEventHandler(
    IAuditRepository repository,
    IValidator<RecordAuditEventCommand> validator)
{
    public async Task<AuditAppendResult> HandleAsync(
        RecordAuditEventCommand command,
        CancellationToken cancellationToken)
    {
        ValidationResult validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            List<ErrorDetail> details = validation.Errors
                .Select(e => new ErrorDetail(e.PropertyName, e.ErrorMessage))
                .ToList();
            throw new OrbitValidationException("Audit event validation failed.", details);
        }

        AuditActorType actorType = Enum.Parse<AuditActorType>(command.ActorType, ignoreCase: true);

        AuditEvent auditEvent = AuditEvent.Create(
            command.EventId,
            command.CorrelationId,
            actorType,
            command.ActorId,
            command.ActorRole,
            command.SourceService,
            command.Action,
            command.ResourceType,
            command.ResourceId,
            command.PreviousState,
            command.NewState,
            command.PayloadJson,
            command.TimestampUtc);

        return await repository.AppendAsync(auditEvent, cancellationToken);
    }
}
