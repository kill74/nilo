namespace Nilo.Domain;

/// <summary>Health state of a monitored task.</summary>
public enum TaskStatus
{
    Pending = 0,
    Healthy = 1,
    Warning = 2,
    Failing = 3,
    Missing = 4,
}
