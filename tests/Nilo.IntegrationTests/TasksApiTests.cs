using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nilo.Web;
using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.IntegrationTests;

public sealed class TasksApiTests(NiloApiFactory factory) : IClassFixture<NiloApiFactory>
{
    private static readonly DateTimeOffset BaseTime = new(2027, 1, 10, 2, 0, 0, TimeSpan.Zero);

    // The API serializes TaskStatus as a string; the test client must read it back the same way.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly NiloApiFactory _factory = factory;

    [Fact]
    public async Task PutCreatesTaskWith201AndRules()
    {
        string task = UniqueTask();
        using HttpClient client = AuthedClient();

        using HttpResponseMessage response = await client.PutAsJsonAsync(
            $"/api/v1/tasks/{task}",
            new PutTaskRequest(60, 15, 2, 0.5m, [2, 3]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        TaskResponse? body = await response.Content.ReadFromJsonAsync<TaskResponse>(JsonOptions);
        Assert.NotNull(body);
        Assert.Equal(task, body.Name);
        Assert.Equal(TaskStatus.Pending, body.Status);
        Assert.Equal(60, body.IntervalMinutes);
        Assert.Equal(15, body.GraceMinutes);
        Assert.Equal(2, body.ZeroTolerance);
        Assert.Equal(0.5m, body.MinRatio);
        Assert.Equal([2, 3], body.WarnExitCodes);
    }

    [Fact]
    public async Task PutUpdatesExistingTaskRulesWith200()
    {
        string task = UniqueTask();
        using HttpClient client = AuthedClient();
        await Put(client, task, new PutTaskRequest(60, 15, 2, 0.5m, [2]), HttpStatusCode.Created);

        using HttpResponseMessage response = await client.PutAsJsonAsync(
            $"/api/v1/tasks/{task}",
            new PutTaskRequest(120, 30, null, null, [7]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        TaskResponse? body = await response.Content.ReadFromJsonAsync<TaskResponse>(JsonOptions);
        Assert.NotNull(body);
        Assert.Equal(120, body.IntervalMinutes);
        Assert.Equal(30, body.GraceMinutes);
        Assert.Null(body.ZeroTolerance);
        Assert.Null(body.MinRatio);
        Assert.Equal([7], body.WarnExitCodes);
    }

    [Theory]
    [InlineData("Invalid_Task", 60, 15, 2, 0.5)]
    [InlineData("valid-name", 0, 15, 2, 0.5)]
    [InlineData("valid-name", 60, -1, 2, 0.5)]
    [InlineData("valid-name", 60, 15, -1, 0.5)]
    [InlineData("valid-name", 60, 15, 2, -0.5)]
    public async Task PutWithInvalidValuesReturns400(string name, int? interval, int grace, int? zeroTolerance, double? minRatio)
    {
        string task = name == "valid-name" ? UniqueTask() : name;
        using HttpClient client = AuthedClient();

        using HttpResponseMessage response = await client.PutAsJsonAsync(
            $"/api/v1/tasks/{task}",
            new PutTaskRequest(interval, grace, zeroTolerance, minRatio is null ? null : (decimal)minRatio.Value, [1]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task GetTasksListsConfiguredTaskWithLatestRun()
    {
        string task = UniqueTask();
        using HttpClient client = AuthedClient();
        await Put(client, task, new PutTaskRequest(60, 15, null, null, []), HttpStatusCode.Created);
        await PostRun(client, task, exitCode: 0, records: 42, minutesOffset: 0);

        using HttpResponseMessage response = await client.GetAsync("/api/v1/tasks");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        List<TaskResponse>? tasks = await response.Content.ReadFromJsonAsync<List<TaskResponse>>(JsonOptions);
        Assert.NotNull(tasks);
        TaskResponse listed = tasks.Single(t => t.Name == task);
        Assert.Equal(TaskStatus.Healthy, listed.Status);
        Assert.Equal(42, listed.LastRunRecords);
        Assert.Equal(0, listed.LastRunExitCode);
        Assert.Equal(BaseTime.AddSeconds(30), listed.LastRunFinishedAt);
    }

    [Fact]
    public async Task GetTasksWithoutAuthReturns401()
    {
        using HttpClient client = _factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync("/api/v1/tasks");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetRunsPaginatesNewestFirstWithMaxPageSize()
    {
        string task = UniqueTask();
        using HttpClient client = AuthedClient();
        for (int i = 0; i < 3; i++)
        {
            await PostRun(client, task, exitCode: 0, records: i, minutesOffset: i);
        }

        using HttpResponseMessage page1 = await client.GetAsync($"/api/v1/tasks/{task}/runs?page=1&pageSize=2");
        RunsPageResponse? first = await page1.Content.ReadFromJsonAsync<RunsPageResponse>(JsonOptions);
        Assert.NotNull(first);
        Assert.Equal(3, first.TotalCount);
        Assert.Equal(2, first.Items.Count);
        Assert.Equal(2, first.Items[0].Records);
        Assert.Equal(1, first.Items[1].Records);

        using HttpResponseMessage page2 = await client.GetAsync($"/api/v1/tasks/{task}/runs?page=2&pageSize=2");
        RunsPageResponse? second = await page2.Content.ReadFromJsonAsync<RunsPageResponse>(JsonOptions);
        Assert.NotNull(second);
        Assert.Single(second.Items);
        Assert.Equal(0, second.Items[0].Records);

        using HttpResponseMessage clamped = await client.GetAsync($"/api/v1/tasks/{task}/runs?pageSize=500");
        RunsPageResponse? clampedBody = await clamped.Content.ReadFromJsonAsync<RunsPageResponse>(JsonOptions);
        Assert.NotNull(clampedBody);
        Assert.Equal(100, clampedBody.PageSize);
    }

    [Fact]
    public async Task GetRunsForUnknownTaskReturns404Problem()
    {
        using HttpClient client = AuthedClient();
        using HttpResponseMessage response = await client.GetAsync($"/api/v1/tasks/{UniqueTask()}/runs");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task StatusIsSerializedAsStringInJson()
    {
        string task = UniqueTask();
        using HttpClient client = AuthedClient();
        await Put(client, task, new PutTaskRequest(60, 15, null, null, []), HttpStatusCode.Created);

        using HttpResponseMessage response = await client.GetAsync("/api/v1/tasks");
        string json = await response.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement found = doc.RootElement.EnumerateArray().Single(e => e.GetProperty("name").GetString() == task);
        Assert.Equal("Pending", found.GetProperty("status").GetString());
    }

    private static string UniqueTask() => $"t{Guid.NewGuid():N}";

    private static async Task Put(HttpClient client, string task, PutTaskRequest request, HttpStatusCode expected)
    {
        using HttpResponseMessage response = await client.PutAsJsonAsync($"/api/v1/tasks/{task}", request);
        Assert.Equal(expected, response.StatusCode);
    }

    private static async Task PostRun(HttpClient client, string task, int exitCode, long records, int minutesOffset)
    {
        PostRunRequest request = new(
            Guid.NewGuid(),
            task,
            BaseTime.AddMinutes(minutesOffset),
            BaseTime.AddMinutes(minutesOffset).AddSeconds(30),
            exitCode,
            records);
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/runs", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private HttpClient AuthedClient()
    {
        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", NiloApiFactory.TestApiKey);
        return client;
    }
}
