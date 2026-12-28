using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using Orbit.BuildingBlocks.Correlation;
using Orbit.BuildingBlocks.Errors;
using SupplierService.Application.Abstractions;
using SupplierService.Domain.Entities;

namespace SupplierService.Application.Commands;

public sealed record CreateSupplierCommand(
    string LegalName,
    string CountryCode,
    string? TaxId,
    string? RegistrationNumber,
    string RiskTier,
    string? IdempotencyKey,
    string ActorId);

public sealed record CreateSupplierOutcome(
    Supplier Supplier,
    bool Created,
    string AuditStatus,
    string? AuditEventId);

public sealed class CreateSupplierValidator : AbstractValidator<CreateSupplierCommand>
{
    public CreateSupplierValidator()
    {
        RuleFor(x => x.LegalName)
            .NotEmpty()
            .MinimumLength(2)
            .MaximumLength(200);

        RuleFor(x => x.CountryCode)
            .NotEmpty()
            .Matches("^[A-Za-z]{2}$")
            .WithMessage("country_code must be a valid 2-letter ISO country code.");

        RuleFor(x => x.TaxId)
            .MaximumLength(64)
            .When(x => x.TaxId is not null);

        RuleFor(x => x.RegistrationNumber)
            .MaximumLength(64)
            .When(x => x.RegistrationNumber is not null);

        RuleFor(x => x.RiskTier)
            .NotEmpty()
            .Must(v => Enum.TryParse<RiskTier>(v, ignoreCase: true, out _))
            .WithMessage("risk_tier must be LOW, MEDIUM, or HIGH.");

        RuleFor(x => x.IdempotencyKey)
            .Length(8, 128)
            .When(x => !string.IsNullOrWhiteSpace(x.IdempotencyKey));
    }
}

public sealed class CreateSupplierHandler(
    ISupplierRepository repository,
    IAuditClient auditClient,
    ICorrelationIdAccessor correlationIdAccessor,
    IValidator<CreateSupplierCommand> validator,
    ILogger<CreateSupplierHandler> logger)
{
    public async Task<CreateSupplierOutcome> HandleAsync(
        CreateSupplierCommand command,
        CancellationToken cancellationToken)
    {
        ValidationResult validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            List<ErrorDetail> details = validation.Errors
                .Select(e => new ErrorDetail(e.PropertyName, e.ErrorMessage))
                .ToList();
            throw new OrbitValidationException("Supplier validation failed.", details);
        }

        RiskTier riskTier = Enum.Parse<RiskTier>(command.RiskTier, ignoreCase: true);
        Supplier candidate = Supplier.Create(
            command.LegalName,
            command.CountryCode,
            command.TaxId,
            command.RegistrationNumber,
            riskTier);

        CreateSupplierPersistenceResult persisted = await repository.CreateAsync(
            candidate,
            string.IsNullOrWhiteSpace(command.IdempotencyKey) ? null : command.IdempotencyKey.Trim(),
            cancellationToken);

        if (persisted.CreatedFromIdempotency)
        {
            logger.LogInformation(
                "Idempotent replay for Supplier {SupplierId}",
                persisted.Supplier.SupplierId);

            return new CreateSupplierOutcome(
                persisted.Supplier,
                Created: false,
                AuditStatus: "IDEMPOTENT_REPLAY",
                AuditEventId: null);
        }

        string correlationId = correlationIdAccessor.CorrelationId;
        string eventId = Guid.NewGuid().ToString("N");
        DateTimeOffset now = DateTimeOffset.UtcNow;

        // Exclude sensitive fields such as tax_id from audit payload snapshots.
        string payloadJson = JsonSerializer.Serialize(new
        {
            supplier_id = persisted.Supplier.SupplierId,
            legal_name = persisted.Supplier.LegalName,
            country_code = persisted.Supplier.CountryCode,
            risk_tier = persisted.Supplier.RiskTier.ToString(),
            onboarding_status = persisted.Supplier.OnboardingStatus.ToString()
        });

        AuditDispatchRequest auditRequest = new(
            eventId,
            correlationId,
            ActorType: "USER",
            ActorId: string.IsNullOrWhiteSpace(command.ActorId) ? "local-analyst" : command.ActorId,
            ActorRole: "PROCUREMENT_ANALYST",
            SourceService: "SupplierService",
            Action: "SUPPLIER_CREATED",
            ResourceType: "SUPPLIER",
            ResourceId: persisted.Supplier.SupplierId,
            PreviousState: null,
            NewState: persisted.Supplier.OnboardingStatus.ToString(),
            PayloadJson: payloadJson,
            TimestampUtc: now);

        AuditDispatchResult auditResult = await auditClient.RecordAuditEventAsync(auditRequest, cancellationToken);
        if (auditResult.Recorded)
        {
            return new CreateSupplierOutcome(
                persisted.Supplier,
                Created: true,
                AuditStatus: "RECORDED",
                AuditEventId: auditResult.EventId);
        }

        logger.LogWarning(
            "Synchronous audit recording failed for Supplier {SupplierId} ({Reason}); queueing durable outbox retry",
            persisted.Supplier.SupplierId,
            auditResult.FailureReason ?? "Unknown");

        AuditOutboxItem outboxItem = new(
            OutboxSk: $"{now:O}#{eventId}",
            EventId: eventId,
            CorrelationId: correlationId,
            ActorType: auditRequest.ActorType,
            ActorId: auditRequest.ActorId,
            ActorRole: auditRequest.ActorRole,
            SourceService: auditRequest.SourceService,
            Action: auditRequest.Action,
            ResourceType: auditRequest.ResourceType,
            ResourceId: auditRequest.ResourceId,
            PreviousState: auditRequest.PreviousState,
            NewState: auditRequest.NewState,
            PayloadJson: auditRequest.PayloadJson,
            CreatedAtUtc: now,
            RetryCount: 0);

        try
        {
            await repository.EnqueueAuditOutboxAsync(outboxItem, cancellationToken);
            return new CreateSupplierOutcome(
                persisted.Supplier,
                Created: true,
                AuditStatus: "PENDING_RETRY",
                AuditEventId: eventId);
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Failed to persist audit outbox item for Supplier {SupplierId}",
                persisted.Supplier.SupplierId);

            return new CreateSupplierOutcome(
                persisted.Supplier,
                Created: true,
                AuditStatus: "FAILED_TO_QUEUE",
                AuditEventId: eventId);
        }
    }
}
