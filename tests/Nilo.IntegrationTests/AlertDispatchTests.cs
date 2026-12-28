using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Nilo.Domain;
using Nilo.Infrastructure;
using Nilo.Web;
using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.IntegrationTests;

public sealed class AlertDispatchTests(NiloApiFactory factory) : IClassFixture<NiloApiFactory>
{
    private readonly NiloApiFactory _factory = factory;

    [Fact]
    public async Task SuccessfulDeliveryMarksAlertSent()
    {
        _factory.Webhook.StatusToReturn = 200;
        (Guid taskId, Guid alertId, string taskName) = await SeedAlertAsync(attempts: 0, nextAttemptAt: DateTimeOffset.UtcNow.AddMinutes(-1));

        await RunDispatcherBrieflyAsync();
        Alert stored = await PollAlertAsync(alertId, a => a.SentAt is not null);

        Assert.NotNull(stored.SentAt);
        Assert.Contains(_factory.Webhook.Bodies, b => b.Contains(taskName, StringComparison.Ordinal));
        Assert.Contains(_factory.Webhook.Bodies, b => b.Contains(alertId.ToString(), StringComparison.OrdinalIgnoreCase));
        _ = taskId;
    }

    [Fact]
    public async Task FailedDeliverySchedulesExponentialBackoff()
    {
        _factory.Webhook.StatusToReturn = 500;
        DateTimeOffset seededAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        (_, Guid alertId, _) = await SeedAlertAsync(attempts: 0, nextAttemptAt: seededAt);

        await RunDispatcherBrieflyAsync();
        Alert stored = await PollAlertAsync(alertId, a => a.Attempts >= 1 && a.SentAt is null);

        Assert.Equal(1, stored.Attempts);
        Assert.True(stored.NextAttemptAt > DateTimeOffset.UtcNow.AddSeconds(20));
        _factory.Webhook.StatusToReturn = 200;
    }

    [Fact]
    public async Task ExhaustedAlertIsNotDeliveredAgain()
    {
        _factory.Webhook.StatusToReturn = 200;
        (_, Guid alertId, _) = await SeedAlertAsync(attempts: AlertRetry.MaxAttempts, nextAttemptAt: DateTimeOffset.UtcNow.AddMinutes(-1));
        int receivedBefore = _factory.Webhook.Bodies.Count;

        await RunDispatcherBrieflyAsync();

        using IServiceScope scope = _factory.Services.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        Alert stored = await db.Alerts.AsNoTracking().SingleAsync(a => a.Id == alertId);
        Assert.Equal(AlertRetry.MaxAttempts, stored.Attempts);
        Assert.Null(stored.SentAt);
        Assert.Equal(receivedBefore, _factory.Webhook.Bodies.Count);
    }

    private static string UniqueTask() => $"t{Guid.NewGuid():N}";

    private async Task<(Guid TaskId, Guid AlertId, string TaskName)> SeedAlertAsync(int attempts, DateTimeOffset nextAttemptAt)
    {
        Guid taskId = Guid.NewGuid();
        Guid alertId = Guid.NewGuid();
        string taskName = UniqueTask();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using IServiceScope scope = _factory.Services.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        db.Tasks.Add(new MonitoredTask
        {
            Id = taskId,
            Name = taskName,
            GraceMinutes = 0,
            Status = TaskStatus.Failing,
            CreatedAt = now.AddDays(-1),
        });
        db.Alerts.Add(new Alert
        {
            Id = alertId,
            TaskId = taskId,
            FromStatus = TaskStatus.Healthy,
            ToStatus = TaskStatus.Failing,
            Reason = "Exit code 1.",
            CreatedAt = now.AddMinutes(-5),
            SentAt = null,
            Attempts = attempts,
            NextAttemptAt = nextAttemptAt,
        });
        await db.SaveChangesAsync();
        return (taskId, alertId, taskName);
    }

    private async Task RunDispatcherBrieflyAsync()
    {
        AlertDispatchService service = new(
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            _factory.Services.GetRequiredService<WebhookSender>(),
            _factory.Services.GetRequiredService<IOptions<NiloOptions>>(),
            TimeProvider.System,
            NullLogger<AlertDispatchService>.Instance,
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

    private async Task<Alert> PollAlertAsync(Guid alertId, Func<Alert, bool> predicate)
    {
        for (int i = 0; i < 100; i++)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
            Alert? alert = await db.Alerts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == alertId);
            if (alert is not null && predicate(alert))
            {
                return alert;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"Alert {alertId} did not reach the expected state in time.");
    }
}
