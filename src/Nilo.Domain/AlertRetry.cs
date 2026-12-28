namespace Nilo.Domain;

/// <summary>Delivery retry policy for outbox alerts: exponential backoff, at most five attempts.</summary>
public static class AlertRetry
{
    public const int MaxAttempts = 5;

    private static readonly TimeSpan BaseDelay = TimeSpan.FromMinutes(1);

    public static bool IsExhausted(int attempts) => attempts >= MaxAttempts;

    /// <summary>
    /// Next attempt time after <paramref name="attempts"/> failed attempts:
    /// 1 minute, then 2, 4, 8 minutes between retries.
    /// </summary>
    public static DateTimeOffset NextAttempt(DateTimeOffset now, int attempts)
    {
        int exponent = Math.Max(attempts - 1, 0);
        return now + TimeSpan.FromTicks(BaseDelay.Ticks * (1L << exponent));
    }
}
