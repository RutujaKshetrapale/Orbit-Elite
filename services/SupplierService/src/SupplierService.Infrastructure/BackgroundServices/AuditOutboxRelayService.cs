using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SupplierService.Application.Abstractions;
using SupplierService.Domain.Entities;

namespace SupplierService.Infrastructure.BackgroundServices;

public sealed class AuditOutboxRelayService(
    IServiceScopeFactory scopeFactory,
    ILogger<AuditOutboxRelayService> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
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
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task FlushPendingAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        ISupplierRepository repository = scope.ServiceProvider.GetRequiredService<ISupplierRepository>();
        IAuditClient auditClient = scope.ServiceProvider.GetRequiredService<IAuditClient>();

        IReadOnlyList<AuditOutboxItem> pending = await repository.GetPendingAuditOutboxAsync(10, cancellationToken);
        foreach (AuditOutboxItem item in pending)
        {
            AuditDispatchResult result = await auditClient.RecordAuditEventAsync(
                new AuditDispatchRequest(
                    item.EventId,
                    item.CorrelationId,
                    item.ActorType,
                    item.ActorId,
                    item.ActorRole,
                    item.SourceService,
                    item.Action,
                    item.ResourceType,
                    item.ResourceId,
                    item.PreviousState,
                    item.NewState,
                    item.PayloadJson,
                    item.CreatedAtUtc),
                cancellationToken);

            if (result.Recorded)
            {
                await repository.DeleteAuditOutboxAsync(item.OutboxSk, cancellationToken);
                logger.LogInformation(
                    "Flushed pending AuditOutbox event {EventId} for {ResourceType}/{ResourceId}",
                    item.EventId,
                    item.ResourceType,
                    item.ResourceId);
            }
        }
    }
}
