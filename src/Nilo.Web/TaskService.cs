using Microsoft.EntityFrameworkCore;
using Nilo.Domain;
using Nilo.Infrastructure;

namespace Nilo.Web;

/// <summary>Task configuration and history reads/writes shared by API and dashboard.</summary>
public sealed partial class TaskService(
    NiloDbContext db,
    TimeProvider timeProvider,
    ILogger<TaskService> logger)
{
    private const int MaxAttempts = 3;
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 100;

    public async Task<IReadOnlyList<TaskResponse>> ListTasksAsync(CancellationToken cancellationToken) =>
        await db.Tasks
            .AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(ToResponse(db.Runs))
            .ToListAsync(cancellationToken);

    public async Task<TaskResponse?> GetTaskAsync(string name, CancellationToken cancellationToken) =>
        await db.Tasks
            .AsNoTracking()
            .Where(t => t.Name == name)
            .Select(ToResponse(db.Runs))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<(bool Created, TaskResponse Task)> PutTaskAsync(
        string name,
        PutTaskRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        List<int> warnExitCodes = request.WarnExitCodes is null
            ? []
            : request.WarnExitCodes.Distinct().ToList();

        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            db.ChangeTracker.Clear();
            try
            {
                MonitoredTask? existing = await db.Tasks
                    .FirstOrDefaultAsync(t => t.Name == name, cancellationToken);
                bool created = existing is null;
                MonitoredTask task;
                if (existing is null)
                {
                    task = MonitoredTask.Create(
                        name,
                        timeProvider.GetUtcNow(),
                        request.IntervalMinutes,
                        request.GraceMinutes,
                        request.ZeroTolerance,
                        request.MinRatio,
                        warnExitCodes);
                    db.Tasks.Add(task);
                }
                else
                {
                    task = existing;
                    task.IntervalMinutes = request.IntervalMinutes;
                    task.GraceMinutes = request.GraceMinutes;
                    task.ZeroTolerance = request.ZeroTolerance;
                    task.MinRatio = request.MinRatio;
                    task.WarnExitCodes = warnExitCodes;
                }

                await db.SaveChangesAsync(cancellationToken);
                LogTaskSaved(logger, name, created);
                TaskResponse saved = await db.Tasks
                    .AsNoTracking()
                    .Where(t => t.Id == task.Id)
                    .Select(ToResponse(db.Runs))
                    .SingleAsync(cancellationToken);
                return (created, saved);
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                LogConcurrencyConflict(logger, name, attempt);
            }
            catch (DbUpdateException) when (attempt < MaxAttempts)
            {
                // Lost the create race against a concurrent writer; retry as an update.
                LogDatabaseConflict(logger, name, attempt);
            }
        }

        throw new InvalidOperationException($"Could not save task '{name}' after {MaxAttempts} attempts.");
    }

    public async Task<RunsPageResponse?> GetRunsAsync(
        string name,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        Guid? taskId = await db.Tasks
            .AsNoTracking()
            .Where(t => t.Name == name)
            .Select(t => (Guid?)t.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (taskId is null)
        {
            return null;
        }

        int safePage = Math.Max(page ?? 1, 1);
        int safePageSize = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        int total = await db.Runs.CountAsync(r => r.TaskId == taskId.Value, cancellationToken);
        List<RunItemResponse> items = await db.Runs
            .AsNoTracking()
            .Where(r => r.TaskId == taskId.Value)
            .OrderByDescending(r => r.FinishedAt)
            .ThenByDescending(r => r.StartedAt)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .Select(r => new RunItemResponse(r.Id, r.StartedAt, r.FinishedAt, r.ExitCode, r.Records))
            .ToListAsync(cancellationToken);
        return new RunsPageResponse(name, safePage, safePageSize, total, items);
    }

    // Latest-run subqueries keep this a single SQL statement instead of one
    // round trip per task.
    private static System.Linq.Expressions.Expression<Func<MonitoredTask, TaskResponse>> ToResponse(
        DbSet<JobRun> runs) =>
        t => new TaskResponse(
            t.Id,
            t.Name,
            t.Status,
            t.IntervalMinutes,
            t.GraceMinutes,
            t.ZeroTolerance,
            t.MinRatio,
            t.WarnExitCodes,
            t.CreatedAt,
            t.LastCompletedAt,
            t.ZeroStreak,
            runs.Where(r => r.TaskId == t.Id)
                .OrderByDescending(r => r.FinishedAt)
                .Select(r => (DateTimeOffset?)r.FinishedAt)
                .FirstOrDefault(),
            runs.Where(r => r.TaskId == t.Id)
                .OrderByDescending(r => r.FinishedAt)
                .Select(r => (int?)r.ExitCode)
                .FirstOrDefault(),
            runs.Where(r => r.TaskId == t.Id)
                .OrderByDescending(r => r.FinishedAt)
                .Select(r => r.Records)
                .FirstOrDefault());

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Concurrency conflict saving task {Task}; retrying (attempt {Attempt}).")]
    private static partial void LogConcurrencyConflict(ILogger logger, string task, int attempt);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Database conflict saving task {Task}; retrying (attempt {Attempt}).")]
    private static partial void LogDatabaseConflict(ILogger logger, string task, int attempt);

    [LoggerMessage(Level = LogLevel.Information, Message = "Task {Task} saved; Created={Created}.")]
    private static partial void LogTaskSaved(ILogger logger, string task, bool created);
}
