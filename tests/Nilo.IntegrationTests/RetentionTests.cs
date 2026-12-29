using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Nilo.Domain;
using Nilo.Infrastructure;
using Nilo.Web;
using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.IntegrationTests;

public sealed class RetentionTests(NiloApiFactory factory) : IClassFixture<NiloApiFactory>
{
    private readonly NiloApiFactory _factory = factory;

    [Fact]
    public async Task DisabledByDefaultKeepsOldRunsAndSentAlerts()
    {
        Seed seed = await SeedAsync();
        RetentionService service = CreateService(new NiloOptions());

        await service.RunOnceAsync(CancellationToken.None);

        Assert.True(await RunExistsAsync(seed.OldRunId));
        Assert.True(await AlertExistsAsync(seed.OldSentAlertId));
    }

    [Fact]
    public async Task DeletesOldRunsAndOldSentAlertsOnly()
    {
        Seed seed = await SeedAsync();
        RetentionService service = CreateService(new NiloOptions
        {
            RetentionEnabled = true,
            RunRetentionDays = 90,
            AlertRetentionDays = 90,
        });

        await service.RunOnceAsync(CancellationToken.None);

        Assert.False(await RunExistsAsync(seed.OldRunId));
        Assert.True(await RunExistsAsync(seed.RecentRunId));
        Assert.False(await AlertExistsAsync(seed.OldSentAlertId));
        Assert.True(await AlertExistsAsync(seed.RecentSentAlertId));
        // Unsent alerts are never deleted, however old: pending and dead-letter
        // rows are the operator's signal that delivery needs attention.
        Assert.True(await AlertExistsAsync(seed.PendingAlertId));
        Assert.True(await AlertExistsAsync(seed.DeadAlertId));
        Assert.True(await TaskExistsAsync(seed.TaskId));
    }

    [Fact]
    public async Task RunRetentionOnlyLeavesSentAlertsUntouched()
    {
        Seed seed = await SeedAsync();
        RetentionService service = CreateService(new NiloOptions
        {
            RetentionEnabled = true,
            RunRetentionDays = 90,
        });

        await service.RunOnceAsync(CancellationToken.None);

        Assert.False(await RunExistsAsync(seed.OldRunId));
        Assert.True(await AlertExistsAsync(seed.OldSentAlertId));
    }

    [Fact]
    public async Task AlertRetentionOnlyLeavesRunsUntouched()
    {
        Seed seed = await SeedAsync();
        RetentionService service = CreateService(new NiloOptions
        {
            RetentionEnabled = true,
            AlertRetentionDays = 90,
        });

        await service.RunOnceAsync(CancellationToken.None);

        Assert.True(await RunExistsAsync(seed.OldRunId));
        Assert.False(await AlertExistsAsync(seed.OldSentAlertId));
    }

    private RetentionService CreateService(NiloOptions options) =>
        new(
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(options),
            TimeProvider.System,
            NullLogger<RetentionService>.Instance);

    private async Task<Seed> SeedAsync()
    {
        Guid taskId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Seed seed = new(
            taskId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid());

        using IServiceScope scope = _factory.Services.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        db.Tasks.Add(new MonitoredTask
        {
            Id = taskId,
            Name = $"t{Guid.NewGuid():N}",
            GraceMinutes = 0,
            Status = TaskStatus.Healthy,
            CreatedAt = now.AddDays(-200),
        });
        db.Runs.Add(Run(seed.OldRunId, taskId, now.AddDays(-100)));
        db.Runs.Add(Run(seed.RecentRunId, taskId, now.AddDays(-1)));
        db.Alerts.Add(Alert(seed.OldSentAlertId, taskId, now.AddDays(-100), sentAt: now.AddDays(-100), attempts: 1));
        db.Alerts.Add(Alert(seed.RecentSentAlertId, taskId, now.AddDays(-1), sentAt: now.AddDays(-1), attempts: 1));
        db.Alerts.Add(Alert(seed.PendingAlertId, taskId, now.AddDays(-100), sentAt: null, attempts: 0));
        db.Alerts.Add(Alert(seed.DeadAlertId, taskId, now.AddDays(-100), sentAt: null, attempts: AlertRetry.MaxAttempts));
        await db.SaveChangesAsync();
        return seed;

        static JobRun Run(Guid id, Guid taskId, DateTimeOffset finishedAt) =>
            new() { Id = id, TaskId = taskId, StartedAt = finishedAt.AddMinutes(-1), FinishedAt = finishedAt, ExitCode = 0, Records = 1 };

        static Alert Alert(Guid id, Guid taskId, DateTimeOffset createdAt, DateTimeOffset? sentAt, int attempts) =>
            new()
            {
                Id = id,
                TaskId = taskId,
                FromStatus = TaskStatus.Healthy,
                ToStatus = TaskStatus.Failing,
                Reason = "Exit code 1.",
                CreatedAt = createdAt,
                SentAt = sentAt,
                Attempts = attempts,
                NextAttemptAt = createdAt,
            };
    }

    private async Task<bool> RunExistsAsync(Guid runId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        return await db.Runs.AsNoTracking().AnyAsync(r => r.Id == runId);
    }

    private async Task<bool> AlertExistsAsync(Guid alertId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        return await db.Alerts.AsNoTracking().AnyAsync(a => a.Id == alertId);
    }

    private async Task<bool> TaskExistsAsync(Guid taskId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        return await db.Tasks.AsNoTracking().AnyAsync(t => t.Id == taskId);
    }

    private sealed record Seed(
        Guid TaskId,
        Guid OldRunId,
        Guid RecentRunId,
        Guid OldSentAlertId,
        Guid RecentSentAlertId,
        Guid PendingAlertId,
        Guid DeadAlertId);
}
