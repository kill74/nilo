using Microsoft.EntityFrameworkCore;
using Nilo.Domain;
using Nilo.Infrastructure;
using Testcontainers.MsSql;
using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.IntegrationTests;

public sealed class DbContextTests : IAsyncLifetime
{
    private readonly MsSqlContainer _container =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await using NiloDbContext context = CreateContext();
        await context.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _container.DisposeAsync();

    [Fact]
    public async Task MigrationCreatesSchemaAndRoundTripsEntities()
    {
        Guid taskId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using NiloDbContext context = CreateContext();
        context.Tasks.Add(new MonitoredTask
        {
            Id = taskId,
            Name = "roundtrip-task",
            IntervalMinutes = 60,
            GraceMinutes = 15,
            ZeroTolerance = 2,
            MinRatio = 0.125m,
            WarnExitCodes = [2, 3],
            Status = TaskStatus.Pending,
            CreatedAt = now,
            ZeroStreak = 0,
        });
        context.Runs.Add(new JobRun
        {
            Id = Guid.NewGuid(),
            TaskId = taskId,
            StartedAt = now.AddMinutes(-3),
            FinishedAt = now,
            ExitCode = 0,
            Records = 42,
        });
        context.Alerts.Add(new Alert
        {
            Id = Guid.NewGuid(),
            TaskId = taskId,
            FromStatus = TaskStatus.Pending,
            ToStatus = TaskStatus.Failing,
            Reason = "Exit code 1.",
            CreatedAt = now,
            Attempts = 0,
            NextAttemptAt = now,
        });
        await context.SaveChangesAsync();

        MonitoredTask? task = await context.Tasks
            .AsNoTracking()
            .SingleAsync(t => t.Id == taskId);
        Assert.Equal("roundtrip-task", task.Name);
        Assert.Equal(0.125m, task.MinRatio);
        Assert.Equal([2, 3], task.WarnExitCodes);
        Assert.NotEmpty(task.RowVersion);

        JobRun? run = await context.Runs.AsNoTracking().SingleAsync(r => r.TaskId == taskId);
        Assert.Equal(42, run.Records);

        Alert? alert = await context.Alerts.AsNoTracking().SingleAsync(a => a.TaskId == taskId);
        Assert.Equal(TaskStatus.Failing, alert.ToStatus);
        Assert.Null(alert.SentAt);
    }

    [Fact]
    public async Task DuplicateTaskNameIsRejected()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using NiloDbContext context = CreateContext();
        context.Tasks.Add(MonitoredTask.Create("dup-task", now, null, 0, null, null, []));
        await context.SaveChangesAsync();

        context.ChangeTracker.Clear();
        context.Tasks.Add(MonitoredTask.Create("dup-task", now, null, 0, null, null, []));
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task DuplicateRunIdIsRejected()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid taskId = Guid.NewGuid();
        Guid runId = Guid.NewGuid();
        await using NiloDbContext context = CreateContext();
        context.Tasks.Add(MonitoredTask.Create("run-dup-task", now, null, 0, null, null, []));
        await context.SaveChangesAsync();
        taskId = await context.Tasks
            .AsNoTracking()
            .Where(t => t.Name == "run-dup-task")
            .Select(t => t.Id)
            .SingleAsync();

        context.Runs.Add(new JobRun
        {
            Id = runId,
            TaskId = taskId,
            StartedAt = now,
            FinishedAt = now,
            ExitCode = 0,
        });
        await context.SaveChangesAsync();

        // A fresh context per request is what the API uses; clear tracking so the
        // duplicate reaches the database instead of EF's identity map.
        context.ChangeTracker.Clear();
        context.Runs.Add(new JobRun
        {
            Id = runId,
            TaskId = taskId,
            StartedAt = now,
            FinishedAt = now,
            ExitCode = 0,
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    private NiloDbContext CreateContext()
    {
        DbContextOptions<NiloDbContext> options = new DbContextOptionsBuilder<NiloDbContext>()
            .UseSqlServer(
                _container.GetConnectionString(),
                sql => sql.MigrationsAssembly(typeof(NiloDbContext).Assembly.GetName().Name))
            .Options;
        return new NiloDbContext(options);
    }
}
