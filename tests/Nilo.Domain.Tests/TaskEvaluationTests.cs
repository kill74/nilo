using Nilo.Domain;

namespace Nilo.Domain.Tests;

public sealed class TaskEvaluationTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Finished = new(2027, 1, 10, 2, 3, 12, TimeSpan.Zero);

    private static MonitoredTask Task(
        TaskStatus status = TaskStatus.Pending,
        int zeroStreak = 0,
        int? zeroTolerance = null,
        decimal? minRatio = null,
        int[]? warnExitCodes = null,
        int? intervalMinutes = null,
        int graceMinutes = 0,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? lastCompletedAt = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = "import-customers",
            IntervalMinutes = intervalMinutes,
            GraceMinutes = graceMinutes,
            ZeroTolerance = zeroTolerance,
            MinRatio = minRatio,
            WarnExitCodes = warnExitCodes is null ? [] : [.. warnExitCodes],
            Status = status,
            CreatedAt = createdAt ?? Now.AddDays(-1),
            LastCompletedAt = lastCompletedAt,
            ZeroStreak = zeroStreak,
        };

    private static JobRun Run(int exitCode = 0, long? records = null, DateTimeOffset? finishedAt = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            StartedAt = Finished.AddMinutes(-3),
            FinishedAt = finishedAt ?? Finished,
            ExitCode = exitCode,
            Records = records,
        };

    private static List<JobRun> HealthyHistory(params long[] recordsList) =>
        recordsList
            .Select((records, i) => new JobRun
            {
                Id = Guid.NewGuid(),
                StartedAt = Finished.AddDays(-1 - i),
                FinishedAt = Finished.AddDays(-1 - i),
                ExitCode = 0,
                Records = records,
            })
            .ToList();

    private static EvaluationResult Evaluate(
        MonitoredTask task,
        JobRun run,
        IReadOnlyList<JobRun>? history = null,
        DateTimeOffset? lastProcessed = null) =>
        TaskEvaluation.Evaluate(task, run, history ?? [], lastProcessed, Now);

    [Fact]
    public void WarnExitCodeIsWarningEvenThoughNonZero()
    {
        EvaluationResult result = Evaluate(Task(warnExitCodes: [2]), Run(exitCode: 2, records: 10));
        Assert.Equal(TaskStatus.Warning, result.NewStatus);
        Assert.False(result.IsStale);
    }

    [Fact]
    public void WarnExitCodeTakesPrecedenceOverZeroRule()
    {
        // Zero streak would fail rule 3, but rule 1 applies first.
        EvaluationResult result = Evaluate(
            Task(warnExitCodes: [2], zeroTolerance: 0, zeroStreak: 5),
            Run(exitCode: 2, records: 0));
        Assert.Equal(TaskStatus.Warning, result.NewStatus);
    }

    [Fact]
    public void WarnExitCodeDoesNotUpdateLastCompletedAt()
    {
        EvaluationResult result = Evaluate(Task(warnExitCodes: [2]), Run(exitCode: 2));
        Assert.False(result.UpdatesLastCompletedAt);
    }

    [Fact]
    public void NonZeroExitCodeIsFailing()
    {
        EvaluationResult result = Evaluate(Task(), Run(exitCode: 1, records: 10));
        Assert.Equal(TaskStatus.Failing, result.NewStatus);
        Assert.True(result.UpdatesLastCompletedAt);
    }

    [Fact]
    public void NonZeroExitCodeTakesPrecedenceOverZeroRule()
    {
        EvaluationResult result = Evaluate(
            Task(zeroTolerance: 0, zeroStreak: 3),
            Run(exitCode: 1, records: 0));
        Assert.Equal(TaskStatus.Failing, result.NewStatus);
        Assert.Contains("Exit code 1", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ExitCodeZeroWithoutRecordsIsHealthy()
    {
        EvaluationResult result = Evaluate(Task(), Run(exitCode: 0, records: null));
        Assert.Equal(TaskStatus.Healthy, result.NewStatus);
    }

    [Fact]
    public void ZeroRecordsBeyondToleranceIsFailing()
    {
        // Tolerance 2 accepts two zero runs; the third fails.
        EvaluationResult result = Evaluate(
            Task(zeroTolerance: 2, zeroStreak: 2),
            Run(exitCode: 0, records: 0));
        Assert.Equal(TaskStatus.Failing, result.NewStatus);
        Assert.Equal(3, result.NewZeroStreak);
    }

    [Fact]
    public void ZeroRecordsAtToleranceIsNotFailing()
    {
        EvaluationResult result = Evaluate(
            Task(zeroTolerance: 2, zeroStreak: 1),
            Run(exitCode: 0, records: 0));
        Assert.Equal(TaskStatus.Healthy, result.NewStatus);
        Assert.Equal(2, result.NewZeroStreak);
    }

    [Fact]
    public void ZeroToleranceZeroFirstZeroRunIsFailing()
    {
        EvaluationResult result = Evaluate(
            Task(zeroTolerance: 0, zeroStreak: 0),
            Run(exitCode: 0, records: 0));
        Assert.Equal(TaskStatus.Failing, result.NewStatus);
    }

    [Fact]
    public void ZeroRuleDisabledWhenToleranceNullButStreakStillCounts()
    {
        EvaluationResult result = Evaluate(
            Task(zeroTolerance: null, zeroStreak: 9),
            Run(exitCode: 0, records: 0));
        Assert.Equal(TaskStatus.Healthy, result.NewStatus);
        Assert.Equal(10, result.NewZeroStreak);
    }

    [Fact]
    public void LowRecordsBelowRatioTimesMedianIsWarning()
    {
        EvaluationResult result = Evaluate(
            Task(minRatio: 0.5m),
            Run(exitCode: 0, records: 40),
            HealthyHistory(100, 100, 100, 100, 100));
        Assert.Equal(TaskStatus.Warning, result.NewStatus);
    }

    [Fact]
    public void RecordsExactlyAtThresholdIsHealthy()
    {
        EvaluationResult result = Evaluate(
            Task(minRatio: 0.5m),
            Run(exitCode: 0, records: 50),
            HealthyHistory(100, 100, 100, 100, 100));
        Assert.Equal(TaskStatus.Healthy, result.NewStatus);
    }

    [Fact]
    public void RatioRuleNeedsAtLeastFiveHealthyRuns()
    {
        EvaluationResult result = Evaluate(
            Task(minRatio: 0.5m),
            Run(exitCode: 0, records: 1),
            HealthyHistory(100, 100, 100, 100));
        Assert.Equal(TaskStatus.Healthy, result.NewStatus);
    }

    [Fact]
    public void RatioRuleUsesOnlyTheLastTenHealthyRuns()
    {
        List<JobRun> history = [];
        for (int i = 0; i < 10; i++)
        {
            history.Add(new JobRun
            {
                Id = Guid.NewGuid(),
                StartedAt = Finished.AddDays(-1 - i),
                FinishedAt = Finished.AddDays(-1 - i),
                ExitCode = 0,
                Records = 100,
            });
        }

        for (int i = 10; i < 20; i++)
        {
            history.Add(new JobRun
            {
                Id = Guid.NewGuid(),
                StartedAt = Finished.AddDays(-1 - i),
                FinishedAt = Finished.AddDays(-1 - i),
                ExitCode = 0,
                Records = 1000,
            });
        }

        // Correct median is 100 (threshold 50): 200 records is healthy. Including
        // the older runs would raise the median to 550 (threshold 275) and warn.
        EvaluationResult result = Evaluate(
            Task(minRatio: 0.5m),
            Run(exitCode: 0, records: 200),
            history);
        Assert.Equal(TaskStatus.Healthy, result.NewStatus);
    }

    [Fact]
    public void RatioRuleEvenCountUsesAverageOfTwoMiddleValues()
    {
        List<JobRun> history = HealthyHistory(100, 100, 100, 200, 200, 200);
        // Median = (100 + 200) / 2 = 150; ratio 1.0 => threshold 150.
        Assert.Equal(
            TaskStatus.Warning,
            Evaluate(Task(minRatio: 1.0m), Run(exitCode: 0, records: 140), history).NewStatus);
        Assert.Equal(
            TaskStatus.Healthy,
            Evaluate(Task(minRatio: 1.0m), Run(exitCode: 0, records: 150), history).NewStatus);
    }

    [Fact]
    public void RatioRuleIgnoresFailedAndZeroRunsInHistory()
    {
        List<JobRun> history = HealthyHistory(100, 100, 100, 100);
        history.Add(new JobRun
        {
            Id = Guid.NewGuid(),
            StartedAt = Finished.AddHours(-1),
            FinishedAt = Finished.AddHours(-1),
            ExitCode = 1,
            Records = 100,
        });
        history.Add(new JobRun
        {
            Id = Guid.NewGuid(),
            StartedAt = Finished.AddHours(-2),
            FinishedAt = Finished.AddHours(-2),
            ExitCode = 0,
            Records = 0,
        });
        // Only four healthy samples, so the ratio rule cannot fire.
        EvaluationResult result = Evaluate(
            Task(minRatio: 0.5m),
            Run(exitCode: 0, records: 1),
            history);
        Assert.Equal(TaskStatus.Healthy, result.NewStatus);
    }

    [Fact]
    public void RatioRuleDisabledWhenMinRatioNull()
    {
        EvaluationResult result = Evaluate(
            Task(minRatio: null),
            Run(exitCode: 0, records: 1),
            HealthyHistory(100, 100, 100, 100, 100));
        Assert.Equal(TaskStatus.Healthy, result.NewStatus);
    }

    [Fact]
    public void NullRecordsSkipsRatioRuleAndLeavesStreakAlone()
    {
        EvaluationResult result = Evaluate(
            Task(minRatio: 0.5m, zeroStreak: 4, zeroTolerance: 1),
            Run(exitCode: 0, records: null),
            HealthyHistory(100, 100, 100, 100, 100));
        Assert.Equal(TaskStatus.Healthy, result.NewStatus);
        Assert.Equal(4, result.NewZeroStreak);
    }

    [Fact]
    public void ZeroStreakResetsOnPositiveRecords()
    {
        EvaluationResult result = Evaluate(Task(zeroStreak: 3), Run(exitCode: 0, records: 5));
        Assert.Equal(0, result.NewZeroStreak);
    }

    [Fact]
    public void ZeroStreakUnchangedWhenRunFails()
    {
        EvaluationResult result = Evaluate(Task(zeroStreak: 3), Run(exitCode: 1, records: 0));
        Assert.Equal(3, result.NewZeroStreak);
    }

    [Fact]
    public void ZeroStreakUnchangedOnWarnExitCode()
    {
        EvaluationResult result = Evaluate(
            Task(zeroStreak: 3, warnExitCodes: [2]),
            Run(exitCode: 2, records: 0));
        Assert.Equal(3, result.NewZeroStreak);
    }

    [Fact]
    public void StaleRunKeepsStatusAndStreak()
    {
        MonitoredTask task = Task(status: TaskStatus.Failing, zeroStreak: 2);
        EvaluationResult result = Evaluate(
            task,
            Run(exitCode: 0, records: 10, finishedAt: Finished.AddHours(-1)),
            lastProcessed: Finished);
        Assert.True(result.IsStale);
        Assert.Equal(TaskStatus.Failing, result.NewStatus);
        Assert.Equal(2, result.NewZeroStreak);
        Assert.False(result.UpdatesLastCompletedAt);
    }

    [Fact]
    public void RunFinishingAtLastProcessedTimeIsNotStale()
    {
        EvaluationResult result = Evaluate(
            Task(status: TaskStatus.Failing),
            Run(exitCode: 0, records: 10, finishedAt: Finished),
            lastProcessed: Finished);
        Assert.False(result.IsStale);
        Assert.Equal(TaskStatus.Healthy, result.NewStatus);
    }

    [Fact]
    public void HealthyRunUpdatesLastCompletedAt()
    {
        Assert.True(Evaluate(Task(), Run(exitCode: 0, records: 1)).UpdatesLastCompletedAt);
    }

    [Fact]
    public void IntervalNullNeverMissing()
    {
        MonitoredTask task = Task(intervalMinutes: null, createdAt: Now.AddDays(-30));
        Assert.False(TaskEvaluation.IsMissing(task, Now, out _));
    }

    [Fact]
    public void BeforeDeadlineNotMissing()
    {
        MonitoredTask task = Task(
            intervalMinutes: 60,
            graceMinutes: 15,
            lastCompletedAt: Now.AddMinutes(-74));
        Assert.False(TaskEvaluation.IsMissing(task, Now, out _));
    }

    [Fact]
    public void ExactlyAtDeadlineNotMissing()
    {
        MonitoredTask task = Task(
            intervalMinutes: 60,
            graceMinutes: 15,
            lastCompletedAt: Now.AddMinutes(-75));
        Assert.False(TaskEvaluation.IsMissing(task, Now, out _));
    }

    [Fact]
    public void AfterDeadlineIsMissing()
    {
        MonitoredTask task = Task(
            intervalMinutes: 60,
            graceMinutes: 15,
            lastCompletedAt: Now.AddMinutes(-76));
        Assert.True(TaskEvaluation.IsMissing(task, Now, out string reason));
        Assert.Contains("deadline", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingUsesCreatedAtWhenNeverCompleted()
    {
        MonitoredTask task = Task(
            intervalMinutes: 60,
            graceMinutes: 0,
            createdAt: Now.AddMinutes(-61),
            lastCompletedAt: null);
        Assert.True(TaskEvaluation.IsMissing(task, Now, out _));
    }

    [Fact]
    public void GraceExtendsTheDeadline()
    {
        MonitoredTask task = Task(
            intervalMinutes: 60,
            graceMinutes: 30,
            lastCompletedAt: Now.AddMinutes(-89));
        Assert.False(TaskEvaluation.IsMissing(task, Now, out _));
    }

    [Theory]
    [InlineData(TaskStatus.Pending, TaskStatus.Healthy, false)]
    [InlineData(TaskStatus.Pending, TaskStatus.Warning, true)]
    [InlineData(TaskStatus.Pending, TaskStatus.Failing, true)]
    [InlineData(TaskStatus.Pending, TaskStatus.Missing, true)]
    [InlineData(TaskStatus.Healthy, TaskStatus.Healthy, false)]
    [InlineData(TaskStatus.Healthy, TaskStatus.Warning, true)]
    [InlineData(TaskStatus.Healthy, TaskStatus.Failing, true)]
    [InlineData(TaskStatus.Healthy, TaskStatus.Missing, true)]
    [InlineData(TaskStatus.Warning, TaskStatus.Healthy, true)]
    [InlineData(TaskStatus.Warning, TaskStatus.Warning, false)]
    [InlineData(TaskStatus.Warning, TaskStatus.Failing, true)]
    [InlineData(TaskStatus.Warning, TaskStatus.Missing, true)]
    [InlineData(TaskStatus.Failing, TaskStatus.Healthy, true)]
    [InlineData(TaskStatus.Failing, TaskStatus.Warning, true)]
    [InlineData(TaskStatus.Failing, TaskStatus.Failing, false)]
    [InlineData(TaskStatus.Failing, TaskStatus.Missing, true)]
    [InlineData(TaskStatus.Missing, TaskStatus.Healthy, true)]
    [InlineData(TaskStatus.Missing, TaskStatus.Warning, true)]
    [InlineData(TaskStatus.Missing, TaskStatus.Failing, true)]
    [InlineData(TaskStatus.Missing, TaskStatus.Missing, false)]
    public void ShouldAlertMatchesTransitionRules(TaskStatus from, TaskStatus to, bool expected) =>
        Assert.Equal(expected, TaskEvaluation.ShouldAlert(from, to));

    [Fact]
    public void CreateStartsPendingWithEmptyStreak()
    {
        MonitoredTask task = MonitoredTask.Create("import-customers", Now, 60, 15, 2, 0.5m, [2]);
        Assert.Equal(TaskStatus.Pending, task.Status);
        Assert.Equal(0, task.ZeroStreak);
        Assert.Null(task.LastCompletedAt);
        Assert.Equal("import-customers", task.Name);
        Assert.Equal([2], task.WarnExitCodes);
    }
}
