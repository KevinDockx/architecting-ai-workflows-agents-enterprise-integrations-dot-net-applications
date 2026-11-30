namespace NorthglassOnboarding.Application.Outbox;

/// <summary>How often a message is tried, and how long the dispatcher waits
/// between attempts.</summary>
public sealed record OutboxRetryPolicy(int MaxAttempts,
    TimeSpan FirstRetryDelay)
{
    /// <summary>Five attempts, waiting 2, 4, 8 and then 16 seconds in
    /// between.</summary>
    public static OutboxRetryPolicy Default { get; } = new(5,
        TimeSpan.FromSeconds(2));

    public TimeSpan DelayAfter(int attempt) => FirstRetryDelay * Math.Pow(2,
        attempt - 1);
}
