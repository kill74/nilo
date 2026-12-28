using Nilo.Domain;

namespace Nilo.Web;

public static class TaskEndpoints
{
    public static IEndpointRouteBuilder MapTaskEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/tasks", ListTasksAsync);
        endpoints.MapPut("/api/v1/tasks/{name}", PutTaskAsync);
        endpoints.MapGet("/api/v1/tasks/{name}/runs", GetRunsAsync);
        return endpoints;
    }

    private static async Task<IResult> ListTasksAsync(
        TaskService service,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<TaskResponse> tasks = await service.ListTasksAsync(cancellationToken);
        return Results.Ok(tasks);
    }

    private static async Task<IResult> PutTaskAsync(
        string name,
        PutTaskRequest request,
        TaskService service,
        CancellationToken cancellationToken)
    {
        if (!TaskName.IsValid(name))
        {
            return Problem("Task must match ^[a-z0-9][a-z0-9-]{0,63}$.", "Invalid task name.");
        }

        if (request.IntervalMinutes is <= 0)
        {
            return Problem("intervalMinutes must be positive when set.", "Invalid interval.");
        }

        if (request.GraceMinutes < 0)
        {
            return Problem("graceMinutes must be zero or greater.", "Invalid grace period.");
        }

        if (request.ZeroTolerance is < 0)
        {
            return Problem("zeroTolerance must be zero or greater when set.", "Invalid zero tolerance.");
        }

        if (request.MinRatio is < 0)
        {
            return Problem("minRatio must be zero or greater when set.", "Invalid minimum ratio.");
        }

        (bool created, TaskResponse task) = await service.PutTaskAsync(name, request, cancellationToken);
        return created
            ? Results.Created($"/api/v1/tasks/{name}", task)
            : Results.Ok(task);
    }

    private static async Task<IResult> GetRunsAsync(
        string name,
        TaskService service,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!TaskName.IsValid(name))
        {
            return Problem("Task must match ^[a-z0-9][a-z0-9-]{0,63}$.", "Invalid task name.");
        }

        RunsPageResponse? runs = await service.GetRunsAsync(name, page, pageSize, cancellationToken);
        return runs is null
            ? Problem($"Task '{name}' was not found.", "Task not found.", StatusCodes.Status404NotFound)
            : Results.Ok(runs);
    }

    private static IResult Problem(string detail, string title, int statusCode = StatusCodes.Status400BadRequest) =>
        Results.Problem(detail: detail, title: title, statusCode: statusCode);
}
