using System.Security.Cryptography;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orbit.BuildingBlocks.Correlation;
using Orbit.BuildingBlocks.Errors;
using SupplierService.Application.Abstractions;
using SupplierService.Domain.Entities;

namespace SupplierService.Application.Commands;

public sealed class AuditOutboxOptions
{
    public const string SectionName = "AuditOutbox";

    public int PollIntervalSeconds { get; set; } = 5;
    public int BatchSize { get; set; } = 10;
    public int MaxRetryAttempts { get; set; } = 5;
    public int BaseBackoffSeconds { get; set; } = 5;
    public int MaxBackoffSeconds { get; set; } = 300;
    public int LeaseDurationSeconds { get; set; } = 30;
    public int InitialSyncGraceSeconds { get; set; } = 5;
}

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
            .Cascade(CascadeMode.Stop)
            .Must(k => !string.IsNullOrWhiteSpace(k))
            .WithMessage("Idempotency-Key header is required.")
            .Must(k => k!.Trim().Length is >= 8 and <= 128)
            .WithMessage("Idempotency-Key must be between 8 and 128 characters.");
    }
}

public static class CreateSupplierRequestHasher
{
    public static string ComputeHash(Supplier supplier)
    {
        ArgumentNullException.ThrowIfNull(supplier);

        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteString("legal_name", supplier.LegalName);
            writer.WriteString("country_code", supplier.CountryCode);

            if (supplier.TaxId is null)
            {
                writer.WriteNull("tax_id");
            }
            else
            {
                writer.WriteString("tax_id", supplier.TaxId);
            }

            if (supplier.RegistrationNumber is null)
            {
                writer.WriteNull("registration_number");
            }
            else
            {
                writer.WriteString("registration_number", supplier.RegistrationNumber);
            }

            writer.WriteString("risk_tier", supplier.RiskTier.ToString());
            writer.WriteEndObject();
        }

        byte[] hash = SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        return Convert.ToHexStringLower(hash);
    }
}

public sealed class CreateSupplierHandler(
    ISupplierRepository repository,
    IAuditClient auditClient,
    ICorrelationIdAccessor correlationIdAccessor,
    IValidator<CreateSupplierCommand> validator,
    IOptions<AuditOutboxOptions> outboxOptionsAccessor,
    TimeProvider timeProvider,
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

        DateTimeOffset now = timeProvider.GetUtcNow().ToUniversalTime();
        AuditOutboxOptions outboxOptions = outboxOptionsAccessor.Value;

        RiskTier riskTier = Enum.Parse<RiskTier>(command.RiskTier, ignoreCase: true);
        Supplier candidate = Supplier.Create(
            command.LegalName,
            command.CountryCode,
            command.TaxId,
            command.RegistrationNumber,
            riskTier,
            now);

        string correlationId = correlationIdAccessor.CorrelationId;
        string eventId = Guid.NewGuid().ToString("N");
        string resolvedActorId = string.IsNullOrWhiteSpace(command.ActorId) ? "local-analyst" : command.ActorId.Trim();

        // Exclude sensitive fields such as tax_id from audit payload snapshots.
        string payloadJson = JsonSerializer.Serialize(new
        {
            supplier_id = candidate.SupplierId,
            legal_name = candidate.LegalName,
            country_code = candidate.CountryCode,
            risk_tier = candidate.RiskTier.ToString(),
            onboarding_status = candidate.OnboardingStatus.ToString()
        });

        AuditOutboxItem outboxItem = AuditOutboxItem.CreatePending(
            eventId: eventId,
            correlationId: correlationId,
            actorType: "USER",
            actorId: resolvedActorId,
            actorRole: "PROCUREMENT_ANALYST",
            sourceService: "SupplierService",
            action: "SUPPLIER_CREATED",
            resourceType: "SUPPLIER",
            resourceId: candidate.SupplierId,
            previousState: null,
            newState: candidate.OnboardingStatus.ToString(),
            payloadJson: payloadJson,
            createdAtUtc: now,
            nextAttemptAtUtc: now.AddSeconds(Math.Max(0, outboxOptions.InitialSyncGraceSeconds)));

        string idempotencyKey = command.IdempotencyKey!.Trim();
        string requestHash = CreateSupplierRequestHasher.ComputeHash(candidate);

        // Persist Supplier, IdempotencyKey (with canonical request hash), and AuditOutboxItem atomically.
        // If persistence fails, no supplier is created and the client receives 503.
        CreateSupplierPersistenceResult persisted = await repository.CreateAsync(
            candidate,
            outboxItem,
            idempotencyKey,
            requestHash,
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
                AuditEventId: persisted.AuditEventId);
        }

        AuditDispatchRequest auditRequest = new(
            eventId,
            correlationId,
            outboxItem.ActorType,
            outboxItem.ActorId,
            outboxItem.ActorRole,
            outboxItem.SourceService,
            outboxItem.Action,
            outboxItem.ResourceType,
            outboxItem.ResourceId,
            outboxItem.PreviousState,
            outboxItem.NewState,
            outboxItem.PayloadJson,
            now);

        AuditDispatchResult auditResult = await auditClient.RecordAuditEventAsync(auditRequest, cancellationToken);
        if (auditResult.Recorded)
        {
            await TryDeleteOutboxAfterSyncAsync(outboxItem, cancellationToken);
            return new CreateSupplierOutcome(
                persisted.Supplier,
                Created: true,
                AuditStatus: "RECORDED",
                AuditEventId: auditResult.EventId);
        }

        if (auditResult.FailureKind == AuditFailureKind.Permanent)
        {
            string failureReason = auditResult.FailureReason ?? "Permanent gRPC rejection";
            logger.LogError(
                "Permanent audit rejection for Supplier {SupplierId} EventId {EventId}: {Reason}; moving outbox item to dead letter",
                persisted.Supplier.SupplierId,
                eventId,
                failureReason);

            await TryMoveToDeadLetterAsync(outboxItem, failureReason, now, cancellationToken);
            return new CreateSupplierOutcome(
                persisted.Supplier,
                Created: true,
                AuditStatus: "DEAD_LETTER",
                AuditEventId: eventId);
        }

        string transientReason = auditResult.FailureReason ?? "Transient audit failure";
        logger.LogWarning(
            "Synchronous audit recording failed transiently for Supplier {SupplierId} ({Reason}); leaving durable outbox item {EventId} for bounded retry",
            persisted.Supplier.SupplierId,
            transientReason,
            eventId);

        await TryScheduleInitialRetryAsync(outboxItem, transientReason, outboxOptions, now, cancellationToken);
        return new CreateSupplierOutcome(
            persisted.Supplier,
            Created: true,
            AuditStatus: "PENDING_RETRY",
            AuditEventId: eventId);
    }

    private async Task TryDeleteOutboxAfterSyncAsync(AuditOutboxItem outboxItem, CancellationToken cancellationToken)
    {
        try
        {
            await repository.DeleteAuditOutboxAsync(outboxItem, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "AuditEvent {EventId} was recorded synchronously but deleting outbox item {OutboxSk} failed; relay will idempotently clean up",
                outboxItem.EventId,
                outboxItem.OutboxSk);
        }
    }

    private async Task TryScheduleInitialRetryAsync(
        AuditOutboxItem outboxItem,
        string reason,
        AuditOutboxOptions options,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        try
        {
            DateTimeOffset nextAttempt = now.AddSeconds(Math.Max(1, options.BaseBackoffSeconds));
            await repository.RescheduleAuditOutboxAsync(
                outboxItem,
                newRetryCount: 0,
                nextAttemptAtUtc: nextAttempt,
                lastAttemptAtUtc: now,
                lastError: reason,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Unable to update initial retry metadata for durable outbox item {EventId}; relay will still process it",
                outboxItem.EventId);
        }
    }

    private async Task TryMoveToDeadLetterAsync(
        AuditOutboxItem outboxItem,
        string reason,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        try
        {
            await repository.MoveToDeadLetterAsync(
                outboxItem,
                finalRetryCount: 0,
                AuditOutboxFailureKind.PERMANENT,
                now,
                reason,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Unable to immediately move permanently rejected outbox item {EventId} to dead letter; relay will isolate it",
                outboxItem.EventId);
        }
    }
}
