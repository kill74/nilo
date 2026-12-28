using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.Web;

public sealed record TaskResponse(
    Guid Id,
    string Name,
    TaskStatus Status,
    int? IntervalMinutes,
    int GraceMinutes,
    int? ZeroTolerance,
    decimal? MinRatio,
    IReadOnlyList<int> WarnExitCodes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastCompletedAt,
    int ZeroStreak,
    DateTimeOffset? LastRunFinishedAt,
    int? LastRunExitCode,
    long? LastRunRecords);

public sealed record PutTaskRequest(
    int? IntervalMinutes,
    int GraceMinutes,
    int? ZeroTolerance,
    decimal? MinRatio,
    IReadOnlyList<int>? WarnExitCodes);

public sealed record RunItemResponse(
    Guid RunId,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    int ExitCode,
    long? Records);

public sealed record RunsPageResponse(
    string Task,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<RunItemResponse> Items);
