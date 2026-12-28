using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nilo.Domain;
using Nilo.Infrastructure;
using Nilo.Web;
using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.IntegrationTests;

public sealed class RunsApiTests(NiloApiFactory factory) : IClassFixture<NiloApiFactory>
{
    private static readonly DateTimeOffset BaseTime = new(2027, 1, 10, 2, 0, 0, TimeSpan.Zero);

    private readonly NiloApiFactory _factory = factory;

    [Fact]
    public async Task ValidRunReturns201CreatesTaskAndStoresRun()
    {
        string task = UniqueTask();
        PostRunRequest request = RunRequest(task, exitCode: 0, records: 250, minutesOffset: 0);

        using HttpClient client = AuthedClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/runs", request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using IServiceScope scope = _factory.Services.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        MonitoredTask stored = await db.Tasks.AsNoTracking().SingleAsync(t => t.Name == task);
        Assert.Equal(TaskStatus.Healthy, stored.Status);
        Assert.Equal(BaseTime.AddSeconds(30), stored.LastCompletedAt);
        int runs = await db.Runs.CountAsync(r => r.TaskId == stored.Id);
        Assert.Equal(1, runs);
        int alerts = await db.Alerts.CountAsync(a => a.TaskId == stored.Id);
        Assert.Equal(0, alerts);
    }

    [Fact]
    public async Task DuplicateRunReturns200AndIsStoredOnce()
    {
        string task = UniqueTask();
        PostRunRequest request = RunRequest(task, exitCode: 0, records: 1, minutesOffset: 1);

        using HttpClient client = AuthedClient();
        using HttpResponseMessage first = await client.PostAsJsonAsync("/api/v1/runs", request);
        using HttpResponseMessage second = await client.PostAsJsonAsync("/api/v1/runs", request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using IServiceScope scope = _factory.Services.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        Guid taskId = await db.Tasks.AsNoTracking().Where(t => t.Name == task).Select(t => t.Id).SingleAsync();
        Assert.Equal(1, await db.Runs.CountAsync(r => r.TaskId == taskId));
    }

    [Fact]
    public async Task MissingAuthReturns401ProblemJson()
    {
        string task = UniqueTask();
        using HttpClient client = _factory.CreateClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/runs",
            RunRequest(task, exitCode: 0, records: 1, minutesOffset: 2));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task WrongApiKeyReturns401()
    {
        string task = UniqueTask();
        using HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-the-key");
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/runs",
            RunRequest(task, exitCode: 0, records: 1, minutesOffset: 3));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task InvalidTaskNameReturns400ProblemJson()
    {
        using HttpClient client = AuthedClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/runs",
            RunRequest("Invalid_Task", exitCode: 0, records: 1, minutesOffset: 4));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task NegativeRecordsReturns400()
    {
        using HttpClient client = AuthedClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/runs",
            RunRequest(UniqueTask(), exitCode: 0, records: -1, minutesOffset: 5));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task FinishedBeforeStartedReturns400()
    {
        PostRunRequest request = new(
            Guid.NewGuid(),
            UniqueTask(),
            BaseTime.AddMinutes(10),
            BaseTime.AddMinutes(9),
            0,
            1);
        using HttpClient client = AuthedClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/runs", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task StatusChangesCreateAlertsOnlyOnTransitions()
    {
        string task = UniqueTask();
        using HttpClient client = AuthedClient();

        await Post(client, RunRequest(task, exitCode: 0, records: 10, minutesOffset: 10), HttpStatusCode.Created);
        await Post(client, RunRequest(task, exitCode: 1, records: null, minutesOffset: 11), HttpStatusCode.Created);
        await Post(client, RunRequest(task, exitCode: 1, records: null, minutesOffset: 12), HttpStatusCode.Created);
        await Post(client, RunRequest(task, exitCode: 0, records: 10, minutesOffset: 13), HttpStatusCode.Created);

        using IServiceScope scope = _factory.Services.CreateScope();

        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        Guid taskId = await db.Tasks.AsNoTracking().Where(t => t.Name == task).Select(t => t.Id).SingleAsync();
        List<Alert> alerts = await db.Alerts
            .AsNoTracking()
            .Where(a => a.TaskId == taskId)
            .OrderBy(a => a.CreatedAt)
            .ThenBy(a => a.ToStatus)
            .ToListAsync();
        Assert.Equal(2, alerts.Count);
        Assert.Equal(TaskStatus.Healthy, alerts[0].FromStatus);
        Assert.Equal(TaskStatus.Failing, alerts[0].ToStatus);
        Assert.Equal(TaskStatus.Failing, alerts[1].FromStatus);
        Assert.Equal(TaskStatus.Healthy, alerts[1].ToStatus);
        MonitoredTask stored = await db.Tasks.AsNoTracking().SingleAsync(t => t.Id == taskId);
        Assert.Equal(TaskStatus.Healthy, stored.Status);
    }

    [Fact]
    public async Task StaleRunIsStoredButDoesNotChangeStatus()
    {
        string task = UniqueTask();
        using HttpClient client = AuthedClient();

        await Post(client, RunRequest(task, exitCode: 1, records: null, minutesOffset: 20), HttpStatusCode.Created);
        // Finished earlier than the failing run: stored, but status must not move.
        await Post(client, RunRequest(task, exitCode: 0, records: 99, minutesOffset: 19), HttpStatusCode.Created);

        using IServiceScope scope = _factory.Services.CreateScope();

        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        MonitoredTask stored = await db.Tasks.AsNoTracking().SingleAsync(t => t.Name == task);
        Assert.Equal(TaskStatus.Failing, stored.Status);
        Assert.Equal(2, await db.Runs.CountAsync(r => r.TaskId == stored.Id));
    }

    [Fact]
    public async Task WarnExitCodeMovesTaskToWarningWithoutUpdatingLastCompletedAt()
    {
        string task = UniqueTask();
        DateTimeOffset seededCompletion = BaseTime.AddMinutes(-60);
        using (IServiceScope seedScope = _factory.Services.CreateScope())
        {
            NiloDbContext db = seedScope.ServiceProvider.GetRequiredService<NiloDbContext>();
            db.Tasks.Add(new MonitoredTask
            {
                Id = Guid.NewGuid(),
                Name = task,
                GraceMinutes = 0,
                WarnExitCodes = [2],
                Status = TaskStatus.Healthy,
                CreatedAt = BaseTime.AddDays(-2),
                LastCompletedAt = seededCompletion,
            });
            await db.SaveChangesAsync();
        }

        using HttpClient client = AuthedClient();
        await Post(client, RunRequest(task, exitCode: 2, records: 3, minutesOffset: 30), HttpStatusCode.Created);

        using IServiceScope scope = _factory.Services.CreateScope();

        NiloDbContext verify = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        MonitoredTask stored = await verify.Tasks.AsNoTracking().SingleAsync(t => t.Name == task);
        Assert.Equal(TaskStatus.Warning, stored.Status);
        Assert.Equal(seededCompletion, stored.LastCompletedAt);
    }

    [Fact]
    public async Task HealthWithoutAuthReturnsHealthy()
    {
        using HttpClient client = _factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        using JsonDocument json = JsonDocument.Parse(body);
        Assert.Equal("Healthy", json.RootElement.GetProperty("status").GetString());
    }

    private static string UniqueTask() => $"t{Guid.NewGuid():N}";

    private static PostRunRequest RunRequest(string task, int exitCode, long? records, int minutesOffset) =>
        new(
            Guid.NewGuid(),
            task,
            BaseTime.AddMinutes(minutesOffset),
            BaseTime.AddMinutes(minutesOffset).AddSeconds(30),
            exitCode,
            records);

    private static async Task Post(HttpClient client, PostRunRequest request, HttpStatusCode expected)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/runs", request);
        Assert.Equal(expected, response.StatusCode);
    }

    private HttpClient AuthedClient()
    {
        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", NiloApiFactory.TestApiKey);
        return client;
    }

}
