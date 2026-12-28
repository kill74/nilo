using Nilo.Domain;

namespace Nilo.Web;

public static class RunEndpoints
{
    public static IEndpointRouteBuilder MapRunEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/runs", RecordRunAsync);
        return endpoints;
    }

    private static async Task<IResult> RecordRunAsync(
        PostRunRequest request,
        RunIngestionService service,
        CancellationToken cancellationToken)
    {
        if (!TaskName.IsValid(request.Task))
        {
            return Results.Problem(
                detail: "Task must match ^[a-z0-9][a-z0-9-]{0,63}$.",
                title: "Invalid task name.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (request.RunId == Guid.Empty)
        {
            return Results.Problem(
                detail: "runId must not be empty.",
                title: "Invalid run identifier.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (request.FinishedAt < request.StartedAt)
        {
            return Results.Problem(
                detail: "finishedAt must not be earlier than startedAt.",
                title: "Invalid run timestamps.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (request.Records is < 0)
        {
            return Results.Problem(
                detail: "records must be zero or greater.",
                title: "Invalid record count.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        (bool created, var newStatus) = await service.RecordRunAsync(request, cancellationToken);
        PostRunResponse body = new(request.RunId, request.Task, newStatus.ToString());
        return created
            ? Results.Created($"/api/v1/tasks/{request.Task}/runs", body)
            : Results.Ok(body);
    }
}
