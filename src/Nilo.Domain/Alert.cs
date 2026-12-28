namespace Nilo.Domain;

/// <summary>Outbox row: a status-change notification awaiting webhook delivery.</summary>
public sealed class Alert
{
    public Guid Id { get; set; }

    public Guid TaskId { get; set; }

    public TaskStatus FromStatus { get; set; }

    public TaskStatus ToStatus { get; set; }

    public string Reason { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }
}
