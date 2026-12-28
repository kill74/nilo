namespace Nilo.Domain;

/// <summary>
/// Pure evaluation rules. Every status decision in the system goes through here.
/// </summary>
public static class TaskEvaluation
{
    /// <summary>
    /// Evaluates <paramref name="run"/> against <paramref name="task"/>.
    /// <paramref name="history"/> holds prior runs of the task (any order);
    /// <paramref name="lastProcessedFinishedAt"/> is the newest finish time already
    /// processed, used to ignore out-of-order runs. <paramref name="now"/> is part of
    /// the contract so callers pass a single clock reading through the use case.
    /// </summary>
    public static EvaluationResult Evaluate(
        MonitoredTask task,
        JobRun run,
        IReadOnlyList<JobRun> history,
        DateTimeOffset? lastProcessedFinishedAt,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(history);
        _ = now;

        if (lastProcessedFinishedAt is { } lastProcessed && run.FinishedAt < lastProcessed)
        {
            return new EvaluationResult(
                task.Status,
                "Out-of-order run ignored for status evaluation.",
                task.ZeroStreak,
                UpdatesLastCompletedAt: false,
                IsStale: true);
        }

        int newZeroStreak = NextZeroStreak(task.ZeroStreak, run);

        // Rule 1: configured warning exit codes win over every other rule.
        if (task.WarnExitCodes.Contains(run.ExitCode))
        {
            return new EvaluationResult(
                TaskStatus.Warning,
                $"Exit code {run.ExitCode} is configured as a warning.",
                newZeroStreak,
                UpdatesLastCompletedAt: false,
                IsStale: false);
        }

        // Rule 2: any other non-zero exit code is a failure.
        if (run.ExitCode != 0)
        {
            return new EvaluationResult(
                TaskStatus.Failing,
                $"Exit code {run.ExitCode}.",
                newZeroStreak,
                UpdatesLastCompletedAt: true,
                IsStale: false);
        }

        // Rule 3: too many consecutive zero-record runs. The streak counts this
        // run, so a tolerance of N accepts N zero runs and fails the (N+1)th.
        if (run.Records == 0
            && task.ZeroTolerance is { } tolerance
            && newZeroStreak > tolerance)
        {
            return new EvaluationResult(
                TaskStatus.Failing,
                $"Zero records for {newZeroStreak} consecutive runs (tolerance {tolerance}).",
                newZeroStreak,
                UpdatesLastCompletedAt: true,
                IsStale: false);
        }

        // Rule 4: suspiciously low record count versus recent healthy runs.
        if (task.MinRatio is { } minRatio
            && run.Records is { } records
            && TryMedianOfRecentHealthy(history, out decimal median)
            && records < minRatio * median)
        {
            return new EvaluationResult(
                TaskStatus.Warning,
                $"Records {records} below {minRatio} x median {median} of recent healthy runs.",
                newZeroStreak,
                UpdatesLastCompletedAt: true,
                IsStale: false);
        }

        return new EvaluationResult(
            TaskStatus.Healthy,
            "Run completed successfully.",
            newZeroStreak,
            UpdatesLastCompletedAt: true,
            IsStale: false);
    }

    /// <summary>
    /// True when the task has missed its deadline:
    /// <c>now &gt; (LastCompletedAt ?? CreatedAt) + IntervalMinutes + GraceMinutes</c>.
    /// </summary>
    public static bool IsMissing(MonitoredTask task, DateTimeOffset now, out string reason)
    {
        ArgumentNullException.ThrowIfNull(task);
        reason = string.Empty;
        if (task.IntervalMinutes is null)
        {
            return false;
        }

        DateTimeOffset basis = task.LastCompletedAt ?? task.CreatedAt;
        DateTimeOffset deadline = basis.AddMinutes(task.IntervalMinutes.Value + (double)task.GraceMinutes);
        if (now <= deadline)
        {
            return false;
        }

        reason = $"No completion since {basis:O}; deadline {deadline:O} exceeded.";
        return true;
    }

    /// <summary>
    /// Alerts fire only on status change: when entering Warning, Failing or
    /// Missing, and on recovery to Healthy from any non-Pending state.
    /// </summary>
    public static bool ShouldAlert(TaskStatus from, TaskStatus to)
    {
        if (from == to)
        {
            return false;
        }

        return to is TaskStatus.Warning or TaskStatus.Failing or TaskStatus.Missing
            || (to == TaskStatus.Healthy && from != TaskStatus.Pending);
    }

    // A failed run must not move the streak in either direction: the counter
    // tracks *successful* runs that produced nothing.
    private static int NextZeroStreak(int current, JobRun run)
    {
        if (run.ExitCode != 0 || run.Records is null)
        {
            return current;
        }

        return run.Records.Value == 0 ? current + 1 : 0;
    }

    // Median needs at least 5 healthy samples and looks at most 10 runs back,
    // so a long-dead baseline cannot mask a recent drop.
    private static bool TryMedianOfRecentHealthy(IReadOnlyList<JobRun> history, out decimal median)
    {
        median = 0m;
        List<long> healthy = history
            .Where(r => r.ExitCode == 0 && r.Records is > 0)
            .OrderByDescending(r => r.FinishedAt)
            .Take(10)
            .Select(r => r.Records!.Value)
            .ToList();
        if (healthy.Count < 5)
        {
            return false;
        }

        healthy.Sort();
        int mid = healthy.Count / 2;
        median = healthy.Count % 2 == 1
            ? healthy[mid]
            : (healthy[mid - 1] + healthy[mid]) / 2m;
        return true;
    }
}
