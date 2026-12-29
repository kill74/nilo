using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nilo.Domain;
using Nilo.Infrastructure;
using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.Web;

/// <summary>
/// Sends due outbox alerts to the configured webhook. A failed delivery
/// increments the attempt counter and reschedules with exponential backoff;
/// after five attempts the alert is left unsent and no longer picked up.
/// </summary>
public sealed partial class AlertDispatchService(
    IServiceScopeFactory scopeFactory,
    WebhookSender webhookSender,
    IOptions<NiloOptions> options,
    TimeProvider timeProvider,
    ILogger<AlertDispatchService> logger,
    TimeSpan? pollInterval = null) : BackgroundService
{
    private const int BatchSize = 20;

    private readonly TimeSpan _pollInterval = pollInterval ?? TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(_pollInterval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // A dispatcher must survive a failed tick and retry on the next one.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogTickFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        string webhookUrl = options.Value.WebhookUrl;
        if (string.IsNullOrWhiteSpace(webhookUrl))
        {
            return;
        }

        using IServiceScope scope = scopeFactory.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        DateTimeOffset now = timeProvider.GetUtcNow();

        List<Alert> due = await db.Alerts
            .Where(a => a.SentAt == null
                && a.Attempts < AlertRetry.MaxAttempts
                && a.NextAttemptAt <= now)
            .OrderBy(a => a.CreatedAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);
        if (due.Count == 0)
        {
            return;
        }

        List<Guid> taskIds = due.Select(a => a.TaskId).Distinct().ToList();
        Dictionary<Guid, string> taskNames = await db.Tasks
            .AsNoTracking()
            .Where(t => taskIds.Contains(t.Id))
            .Select(t => new { t.Id, t.Name })
            .ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);

        foreach (Alert alert in due)
        {
            alert.Attempts++;
            string taskName = taskNames.GetValueOrDefault(alert.TaskId, "unknown");
            WebhookAlert payload = new(
                alert.Id,
                taskName,
                alert.FromStatus.ToString(),
                alert.ToStatus.ToString(),
                alert.Reason,
                alert.CreatedAt);
            bool delivered = await webhookSender.SendAsync(webhookUrl, payload, cancellationToken);
            if (delivered)
            {
                alert.SentAt = now;
                LogDelivered(logger, alert.Id, alert.TaskId);
            }
            else if (AlertRetry.IsExhausted(alert.Attempts))
            {
                LogExhausted(logger, alert.Id, alert.TaskId, taskName, alert.ToStatus, alert.CreatedAt, alert.Attempts);
            }
            else
            {
                alert.NextAttemptAt = AlertRetry.NextAttempt(now, alert.Attempts);
                LogFailed(logger, alert.Id, alert.Attempts, alert.NextAttemptAt);
            }

            await db.SaveChangesAsync(cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Alert dispatcher tick failed; retrying on the next tick.")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Delivered alert {AlertId} for task {TaskId}.")]
    private static partial void LogDelivered(ILogger logger, Guid alertId, Guid taskId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Delivery of alert {AlertId} failed (attempt {Attempts}); next attempt at {NextAttemptAt}.")]
    private static partial void LogFailed(ILogger logger, Guid alertId, int attempts, DateTimeOffset nextAttemptAt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Alert {AlertId} for task {TaskId} ({TaskName}) to {ToStatus} exhausted after {Attempts} attempts; created {CreatedAt} and will not be retried.")]
    private static partial void LogExhausted(ILogger logger, Guid alertId, Guid taskId, string taskName, TaskStatus toStatus, DateTimeOffset createdAt, int attempts);
}
