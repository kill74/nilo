using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Nilo.Domain;
using Nilo.Infrastructure;
using Nilo.Web;
using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.IntegrationTests;

public sealed class MonitorTests(NiloApiFactory factory) : IClassFixture<NiloApiFactory>
{
    private readonly NiloApiFactory _factory = factory;

    [Fact]
    public async Task MonitorMarksOverdueTaskMissingAndCreatesAlert()
    {
        string task = UniqueTask();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid taskId = await SeedTaskAsync(task, status: TaskStatus.Healthy, intervalMinutes: 60, graceMinutes: 0, lastCompletedAt: now.AddHours(-2));

        await RunMonitorBrieflyAsync();

        await using ScopeProbe probe = Db();
        MonitoredTask stored = await probe.Db.Tasks.AsNoTracking().SingleAsync(t => t.Id == taskId);
        Assert.Equal(TaskStatus.Missing, stored.Status);
        Alert alert = await probe.Db.Alerts.AsNoTracking().SingleAsync(a => a.TaskId == taskId);
        Assert.Equal(TaskStatus.Healthy, alert.FromStatus);
        Assert.Equal(TaskStatus.Missing, alert.ToStatus);
        Assert.Contains("deadline", alert.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MonitorLeavesTaskAloneBeforeDeadline()
    {
        string task = UniqueTask();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid taskId = await SeedTaskAsync(task, status: TaskStatus.Healthy, intervalMinutes: 60, graceMinutes: 15, lastCompletedAt: now.AddMinutes(-30));

        await RunMonitorBrieflyAsync();

        await using ScopeProbe probe = Db();
        MonitoredTask stored = await probe.Db.Tasks.AsNoTracking().SingleAsync(t => t.Id == taskId);
        Assert.Equal(TaskStatus.Healthy, stored.Status);
        Assert.Equal(0, await probe.Db.Alerts.CountAsync(a => a.TaskId == taskId));
    }

    [Fact]
    public async Task MonitorSkipsTasksWithoutInterval()
    {
        string task = UniqueTask();
        Guid taskId = await SeedTaskAsync(task, status: TaskStatus.Pending, intervalMinutes: null, graceMinutes: 0, lastCompletedAt: null);

        await RunMonitorBrieflyAsync();

        await using ScopeProbe probe = Db();
        MonitoredTask stored = await probe.Db.Tasks.AsNoTracking().SingleAsync(t => t.Id == taskId);
        Assert.Equal(TaskStatus.Pending, stored.Status);
        Assert.Equal(0, await probe.Db.Alerts.CountAsync(a => a.TaskId == taskId));
    }

    [Fact]
    public async Task MonitorDoesNotAlertAgainWhenAlreadyMissing()
    {
        string task = UniqueTask();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid taskId = await SeedTaskAsync(task, status: TaskStatus.Missing, intervalMinutes: 60, graceMinutes: 0, lastCompletedAt: now.AddHours(-3));

        await RunMonitorBrieflyAsync();

        await using ScopeProbe probe = Db();
        MonitoredTask stored = await probe.Db.Tasks.AsNoTracking().SingleAsync(t => t.Id == taskId);
        Assert.Equal(TaskStatus.Missing, stored.Status);
        Assert.Equal(0, await probe.Db.Alerts.CountAsync(a => a.TaskId == taskId));
    }

    private static string UniqueTask() => $"t{Guid.NewGuid():N}";

    private async Task<Guid> SeedTaskAsync(
        string name,
        TaskStatus status,
        int? intervalMinutes,
        int graceMinutes,
        DateTimeOffset? lastCompletedAt)
    {
        Guid taskId = Guid.NewGuid();
        using IServiceScope scope = _factory.Services.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        db.Tasks.Add(new MonitoredTask
        {
            Id = taskId,
            Name = name,
            IntervalMinutes = intervalMinutes,
            GraceMinutes = graceMinutes,
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
            LastCompletedAt = lastCompletedAt,
        });
        await db.SaveChangesAsync();
        return taskId;
    }

    // A one-second poll interval keeps the test fast while exercising the
    // real background loop instead of a copy of its logic.
    private async Task RunMonitorBrieflyAsync()
    {
        MissingMonitorService service = new(
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            NullLogger<MissingMonitorService>.Instance,
            TimeSpan.FromSeconds(1));
        await service.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    private ScopeProbe Db() => new(_factory.Services.CreateScope());

    private sealed class ScopeProbe(IServiceScope scope) : IAsyncDisposable
    {
        public NiloDbContext Db { get; } = scope.ServiceProvider.GetRequiredService<NiloDbContext>();

        public ValueTask DisposeAsync()
        {
            scope.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
