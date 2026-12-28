namespace Nilo.Domain;

/// <summary>Outcome of evaluating one run against a task.</summary>
/// <param name="NewStatus">Status the task should move to.</param>
/// <param name="Reason">Human-readable explanation, stored on the alert if one is raised.</param>
/// <param name="NewZeroStreak">Zero streak after this run.</param>
/// <param name="UpdatesLastCompletedAt">Whether this run advances the completion deadline.</param>
/// <param name="IsStale">Whether the run predates the last processed run and must not change state.</param>
public sealed record EvaluationResult(
    TaskStatus NewStatus,
    string Reason,
    int NewZeroStreak,
    bool UpdatesLastCompletedAt,
    bool IsStale);
