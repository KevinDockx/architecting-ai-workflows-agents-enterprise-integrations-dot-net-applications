namespace NorthglassOnboarding.Application.Outbox;

/// <summary>
/// Does the work one type of outbox message stands for. Delivery is at least
/// once, so the
/// same message can arrive again, and a handler must not repeat its business
/// effect when
/// it does. Handlers never save; the dispatcher commits their changes together
/// with the
/// message bookkeeping.
/// </summary>
public interface IOutboxMessageHandler
{
    string MessageType { get; }

    Task<OutboxHandlingResult> HandleAsync(OutboxMessage message,
        CancellationToken cancellationToken = default);

    /// <summary>Retries are exhausted. The handler decides what giving up means
    /// for the business.</summary>
    Task GiveUpAsync(OutboxMessage message,
        CancellationToken cancellationToken = default);
}

public sealed record OutboxHandlingResult(bool Succeeded,
    string? Error)
{
    public static OutboxHandlingResult Done { get; } = new(true,
        null);

    public static OutboxHandlingResult Retry(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new(false,
            error);
    }
}
