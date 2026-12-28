namespace Nilo.Web;

public sealed record PostRunRequest(
    Guid RunId,
    string Task,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    int ExitCode,
    long? Records);

public sealed record PostRunResponse(Guid RunId, string Task, string Status);
