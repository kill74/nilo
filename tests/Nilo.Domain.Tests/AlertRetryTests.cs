using Nilo.Domain;

namespace Nilo.Domain.Tests;

public sealed class AlertRetryTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 3, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(4, 8)]
    public void NextAttemptDoublesTheDelayEachTime(int attempts, int expectedMinutes)
    {
        DateTimeOffset next = AlertRetry.NextAttempt(Now, attempts);
        Assert.Equal(Now.AddMinutes(expectedMinutes), next);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    public void ExhaustedAtFiveAttempts(int attempts, bool expected) =>
        Assert.Equal(expected, AlertRetry.IsExhausted(attempts));
}
