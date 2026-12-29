using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SupplierService.Application.Abstractions;
using SupplierService.Application.Commands;
using SupplierService.Domain.Entities;

namespace SupplierService.Infrastructure.BackgroundServices;

public sealed record OutboxFlushSummary(
    int DeliveredCount,
    int RescheduledCount,
    int DeadLetteredCount,
    int SkippedCount);

public sealed class AuditOutboxRelayService(
    IServiceScopeFactory scopeFactory,
    IOptions<AuditOutboxOptions> optionsAccessor,
    TimeProvider timeProvider,
    ILogger<AuditOutboxRelayService> logger) : BackgroundService
{
    private readonly string _workerId = $"relay-{Environment.MachineName}-{Guid.NewGuid():N}";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan pollInterval = TimeSpan.FromSeconds(Math.Max(1, optionsAccessor.Value.PollIntervalSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await FlushPendingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Audit outbox relay iteration failed");
            }

            try
            {
                await Task.Delay(pollInterval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task<OutboxFlushSummary> FlushPendingAsync(CancellationToken cancellationToken)
    {
        AuditOutboxOptions options = optionsAccessor.Value;
        int batchSize = Math.Clamp(options.BatchSize, 1, 100);
        int maxRetries = Math.Max(1, options.MaxRetryAttempts);
        TimeSpan leaseDuration = TimeSpan.FromSeconds(Math.Max(5, options.LeaseDurationSeconds));

        using IServiceScope scope = scopeFactory.CreateScope();
        ISupplierRepository repository = scope.ServiceProvider.GetRequiredService<ISupplierRepository>();
        IAuditClient auditClient = scope.ServiceProvider.GetRequiredService<IAuditClient>();

        DateTimeOffset now = timeProvider.GetUtcNow().ToUniversalTime();
        IReadOnlyList<AuditOutboxItem> pending = await repository.GetPendingAuditOutboxAsync(batchSize, now, cancellationToken);

        int delivered = 0;
        int rescheduled = 0;
        int deadLettered = 0;
        int skipped = 0;

        foreach (AuditOutboxItem item in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                DateTimeOffset attemptAt = timeProvider.GetUtcNow().ToUniversalTime();
                AuditOutboxItem? claimed = await repository.TryClaimAuditOutboxAsync(
                    item,
                    _workerId,
                    attemptAt.Add(leaseDuration),
                    attemptAt,
                    cancellationToken);

                if (claimed is null)
                {
                    skipped++;
                    continue;
                }

                AuditDispatchResult result = await auditClient.RecordAuditEventAsync(
                    new AuditDispatchRequest(
                        claimed.EventId,
                        claimed.CorrelationId,
                        claimed.ActorType,
                        claimed.ActorId,
                        claimed.ActorRole,
                        claimed.SourceService,
                        claimed.Action,
                        claimed.ResourceType,
                        claimed.ResourceId,
                        claimed.PreviousState,
                        claimed.NewState,
                        claimed.PayloadJson,
                        claimed.CreatedAtUtc),
                    cancellationToken);

                if (result.Recorded)
                {
                    await repository.DeleteAuditOutboxAsync(claimed, cancellationToken);
                    delivered++;
                    logger.LogInformation(
                        "Flushed pending AuditOutbox event {EventId} for {ResourceType}/{ResourceId}",
                        claimed.EventId,
                        claimed.ResourceType,
                        claimed.ResourceId);
                    continue;
                }

                int nextRetryCount = claimed.RetryCount + 1;
                string reason = result.FailureReason ?? "AuditService delivery failed";

                if (result.FailureKind == AuditFailureKind.Permanent)
                {
                    await repository.MoveToDeadLetterAsync(
                        claimed,
                        nextRetryCount,
                        AuditOutboxFailureKind.PERMANENT,
                        attemptAt,
                        reason,
                        cancellationToken);

                    deadLettered++;
                    logger.LogError(
                        "Moved permanently failing AuditOutbox event {EventId} ({ResourceType}/{ResourceId}) to dead letter: {Reason}",
                        claimed.EventId,
                        claimed.ResourceType,
                        claimed.ResourceId,
                        reason);
                    continue;
                }

                if (nextRetryCount >= maxRetries)
                {
                    await repository.MoveToDeadLetterAsync(
                        claimed,
                        nextRetryCount,
                        AuditOutboxFailureKind.RETRIES_EXHAUSTED,
                        attemptAt,
                        reason,
                        cancellationToken);

                    deadLettered++;
                    logger.LogError(
                        "Exhausted {MaxRetryAttempts} retries for AuditOutbox event {EventId} ({ResourceType}/{ResourceId}); moved to dead letter: {Reason}",
                        maxRetries,
                        claimed.EventId,
                        claimed.ResourceType,
                        claimed.ResourceId,
                        reason);
                    continue;
                }

                DateTimeOffset nextAttempt = attemptAt.Add(ComputeBackoff(nextRetryCount, options));
                await repository.RescheduleAuditOutboxAsync(
                    claimed,
                    nextRetryCount,
                    nextAttempt,
                    attemptAt,
                    reason,
                    cancellationToken);

                rescheduled++;
                logger.LogWarning(
                    "Rescheduled AuditOutbox event {EventId} (attempt {RetryCount}/{MaxRetries}) for {NextAttemptAtUtc:O}: {Reason}",
                    claimed.EventId,
                    nextRetryCount,
                    maxRetries,
                    nextAttempt,
                    reason);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                skipped++;
                logger.LogError(
                    ex,
                    "Unexpected error processing AuditOutbox event {EventId} ({OutboxSk}); continuing batch",
                    item.EventId,
                    item.OutboxSk);
            }
        }

        return new OutboxFlushSummary(delivered, rescheduled, deadLettered, skipped);
    }

    public static TimeSpan ComputeBackoff(int retryAttemptNumber, AuditOutboxOptions options)
    {
        int baseSeconds = Math.Max(1, options.BaseBackoffSeconds);
        int maxSeconds = Math.Max(baseSeconds, options.MaxBackoffSeconds);
        int exponent = Math.Clamp(retryAttemptNumber - 1, 0, 20);
        double rawSeconds = baseSeconds * Math.Pow(2, exponent);
        return TimeSpan.FromSeconds(Math.Min(maxSeconds, rawSeconds));
    }
}
