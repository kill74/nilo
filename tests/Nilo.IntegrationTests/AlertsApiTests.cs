using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nilo.Domain;
using Nilo.Infrastructure;
using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.IntegrationTests;

public sealed class AlertsApiTests(NiloApiFactory factory) : IClassFixture<NiloApiFactory>
{
    private readonly NiloApiFactory _factory = factory;

    [Fact]
    public async Task DeadAlertsAreListedByDefault()
    {
        (Guid deadId, string taskName) = await SeedAlertAsync(attempts: AlertRetry.MaxAttempts);

        using HttpClient client = AuthedClient();
        using HttpResponseMessage response = await client.GetAsync("/api/v1/alerts");
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(body);
        Assert.Equal("dead", json.RootElement.GetProperty("state").GetString());
        JsonElement items = json.RootElement.GetProperty("items");
        Assert.Contains(items.EnumerateArray(), a => a.GetProperty("id").GetGuid() == deadId);
        Assert.Contains(items.EnumerateArray(), a => a.GetProperty("taskName").GetString() == taskName);
    }

    [Fact]
    public async Task PendingAlertsCanBeListedExplicitly()
    {
        (Guid pendingId, _) = await SeedAlertAsync(attempts: 0, nextAttemptAt: DateTimeOffset.UtcNow.AddDays(1));

        using HttpClient client = AuthedClient();
        using HttpResponseMessage response = await client.GetAsync("/api/v1/alerts?state=pending");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        using JsonDocument json = JsonDocument.Parse(body);
        JsonElement items = json.RootElement.GetProperty("items");
        Assert.Contains(items.EnumerateArray(), a => a.GetProperty("id").GetGuid() == pendingId);
    }

    [Fact]
    public async Task InvalidStateReturns400()
    {
        using HttpClient client = AuthedClient();

        using HttpResponseMessage response = await client.GetAsync("/api/v1/alerts?state=bogus");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AlertsRequireAuthentication()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/v1/alerts");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task MetricsExposeAlertGauges()
    {
        await SeedAlertAsync(attempts: AlertRetry.MaxAttempts);

        using HttpClient client = AuthedClient();
        using HttpResponseMessage response = await client.GetAsync("/api/v1/metrics");
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("# TYPE nilo_alerts_dead gauge", body, StringComparison.Ordinal);
        Assert.True(MetricValue(body, "nilo_alerts_dead") >= 1);
        Assert.True(MetricValue(body, "nilo_tasks_total") >= 1);
    }

    [Fact]
    public async Task HealthReportsAlertCounts()
    {
        await SeedAlertAsync(attempts: AlertRetry.MaxAttempts);

        using HttpClient client = _factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync("/health");
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(body);
        Assert.Equal("Healthy", json.RootElement.GetProperty("status").GetString());
        Assert.True(json.RootElement.GetProperty("deadAlerts").GetInt32() >= 1);
        Assert.True(json.RootElement.GetProperty("pendingAlerts").GetInt32() >= 0);
        Assert.True(json.RootElement.TryGetProperty("webhookConfigured", out _));
    }

    private static int MetricValue(string body, string name)
    {
        foreach (string line in body.Split('\n'))
        {
            if (line.StartsWith($"{name} ", StringComparison.Ordinal))
            {
                return int.Parse(line[(name.Length + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return -1;
    }

    private HttpClient AuthedClient()
    {
        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", NiloApiFactory.TestApiKey);
        return client;
    }

    private async Task<(Guid AlertId, string TaskName)> SeedAlertAsync(
        int attempts,
        DateTimeOffset? nextAttemptAt = null)
    {
        Guid taskId = Guid.NewGuid();
        Guid alertId = Guid.NewGuid();
        string taskName = $"t{Guid.NewGuid():N}";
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
            CreatedAt = now,
            SentAt = null,
            Attempts = attempts,
            NextAttemptAt = nextAttemptAt ?? now,
        });
        await db.SaveChangesAsync();
        return (alertId, taskName);
    }
}
