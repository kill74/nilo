using Microsoft.EntityFrameworkCore;
using Nilo.Domain;
using Nilo.Infrastructure;
using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.Web;

/// <summary>
/// Records one agent-reported run. The run, the task's new status and any alert
/// are written by a single SaveChanges, so the outbox row commits atomically
/// with the state change that produced it. Concurrency conflicts (including
/// duplicate-name races when two agents create the same task) retry the whole
/// operation up to three times.
/// </summary>
public sealed partial class RunIngestionService(
    NiloDbContext db,
    TimeProvider timeProvider,
    ILogger<RunIngestionService> logger)
{
    private const int MaxAttempts = 3;

    // Enough prior runs to always find the ten most recent healthy ones.
    private const int HistoryLimit = 100;

    public async Task<(bool Created, TaskStatus Status)> RecordRunAsync(
        PostRunRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            db.ChangeTracker.Clear();
            try
            {
                return await RecordOnceAsync(request, cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                LogConcurrencyConflict(logger, request.RunId, request.Task, attempt);
            }
            catch (DbUpdateException) when (attempt < MaxAttempts)
            {
                // A concurrent request may have won the race. If it recorded this
                // run, the correct outcome is the idempotent duplicate response.
                if (await RunExistsAsync(request.RunId, cancellationToken))
                {
                    return (false, await StatusOfRunAsync(request.RunId, cancellationToken));
                }

                LogDatabaseConflict(logger, request.RunId, request.Task, attempt);
            }
        }

        throw new InvalidOperationException(
            $"Could not record run {request.RunId} after {MaxAttempts} attempts.");
    }

    private async Task<(bool Created, TaskStatus Status)> RecordOnceAsync(
        PostRunRequest request,
        CancellationToken cancellationToken)
    {
        if (await RunExistsAsync(request.RunId, cancellationToken))
        {
            return (false, await StatusOfRunAsync(request.RunId, cancellationToken));
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        MonitoredTask? task = await db.Tasks
            .FirstOrDefaultAsync(t => t.Name == request.Task, cancellationToken);
        if (task is null)
        {
            task = MonitoredTask.Create(request.Task, now, intervalMinutes: null, graceMinutes: 0, null, null, []);
            db.Tasks.Add(task);
        }

        List<JobRun> history = await db.Runs
            .AsNoTracking()
            .Where(r => r.TaskId == task.Id)
            .OrderByDescending(r => r.FinishedAt)
            .Take(HistoryLimit)
            .ToListAsync(cancellationToken);
        DateTimeOffset? lastProcessed = history.Count > 0 ? history[0].FinishedAt : null;

        JobRun run = new()
        {
            Id = request.RunId,
            TaskId = task.Id,
            StartedAt = request.StartedAt.ToUniversalTime(),
            FinishedAt = request.FinishedAt.ToUniversalTime(),
            ExitCode = request.ExitCode,
            Records = request.Records,
        };

        EvaluationResult evaluation = TaskEvaluation.Evaluate(task, run, history, lastProcessed, now);
        TaskStatus fromStatus = task.Status;
        if (!evaluation.IsStale)
        {
            task.Status = evaluation.NewStatus;
            task.ZeroStreak = evaluation.NewZeroStreak;
            if (evaluation.UpdatesLastCompletedAt)
            {
                task.LastCompletedAt = run.FinishedAt;
            }

            if (TaskEvaluation.ShouldAlert(fromStatus, evaluation.NewStatus))
            {
                db.Alerts.Add(new Alert
                {
                    Id = Guid.NewGuid(),
                    TaskId = task.Id,
                    FromStatus = fromStatus,
                    ToStatus = evaluation.NewStatus,
                    Reason = evaluation.Reason,
                    CreatedAt = now,
                    SentAt = null,
                    Attempts = 0,
                    NextAttemptAt = now,
                });
            }
        }

        db.Runs.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        return (true, task.Status);
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Concurrency conflict recording run {RunId} for task {Task}; retrying (attempt {Attempt}).")]
    private static partial void LogConcurrencyConflict(ILogger logger, Guid runId, string task, int attempt);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Database conflict recording run {RunId} for task {Task}; retrying (attempt {Attempt}).")]
    private static partial void LogDatabaseConflict(ILogger logger, Guid runId, string task, int attempt);

    private async Task<bool> RunExistsAsync(Guid runId, CancellationToken cancellationToken) =>
        await db.Runs.AsNoTracking().AnyAsync(r => r.Id == runId, cancellationToken);

    private async Task<TaskStatus> StatusOfRunAsync(Guid runId, CancellationToken cancellationToken)
    {
        Guid taskId = await db.Runs
            .AsNoTracking()
            .Where(r => r.Id == runId)
            .Select(r => r.TaskId)
            .SingleAsync(cancellationToken);
        return await db.Tasks
            .AsNoTracking()
            .Where(t => t.Id == taskId)
            .Select(t => t.Status)
            .SingleAsync(cancellationToken);
    }
}
