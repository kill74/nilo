using TaskStatus = Nilo.Domain.TaskStatus;

namespace Nilo.Web;

public sealed record AlertResponse(
    Guid Id,
    Guid TaskId,
    string TaskName,
    TaskStatus FromStatus,
    TaskStatus ToStatus,
    string Reason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    int Attempts,
    DateTimeOffset NextAttemptAt);

public sealed record AlertPageResponse(
    string State,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<AlertResponse> Items);

public sealed record AlertCounts(int Pending, int Dead, int Tasks);
