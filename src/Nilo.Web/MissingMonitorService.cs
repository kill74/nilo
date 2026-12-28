using Microsoft.EntityFrameworkCore;
using Nilo.Domain;
using Nilo.Infrastructure;
using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.Web;

/// <summary>
/// Every minute, moves tasks past their completion deadline to Missing and
/// writes the alert in the same save, so a status change is never lost.
/// </summary>
public sealed partial class MissingMonitorService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<MissingMonitorService> logger,
    TimeSpan? pollInterval = null) : BackgroundService
{
    private readonly TimeSpan _pollInterval = pollInterval ?? TimeSpan.FromSeconds(60);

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
#pragma warning disable CA1031 // A monitor must survive a failed tick and retry on the next one.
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
        using IServiceScope scope = scopeFactory.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        DateTimeOffset now = timeProvider.GetUtcNow();

        List<MonitoredTask> candidates = await db.Tasks
            .Where(t => t.IntervalMinutes != null && t.Status != TaskStatus.Missing)
            .ToListAsync(cancellationToken);

        bool changed = false;
        foreach (MonitoredTask task in candidates)
        {
            if (!TaskEvaluation.IsMissing(task, now, out string reason))
            {
                continue;
            }

            TaskStatus fromStatus = task.Status;
            task.Status = TaskStatus.Missing;
            changed = true;
            if (TaskEvaluation.ShouldAlert(fromStatus, TaskStatus.Missing))
            {
                db.Alerts.Add(new Alert
                {
                    Id = Guid.NewGuid(),
                    TaskId = task.Id,
                    FromStatus = fromStatus,
                    ToStatus = TaskStatus.Missing,
                    Reason = reason,
                    CreatedAt = now,
                    SentAt = null,
                    Attempts = 0,
                    NextAttemptAt = now,
                });
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Missing-task monitor tick failed; retrying on the next tick.")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);
}
