using System.Text.Json;

namespace NorthglassOnboarding.Application.Outbox;

/// <summary>
/// Work the application has committed to doing, recorded in the same
/// transaction as the
/// state change that produced it. If the state change is saved, so is the
/// message; if it
/// is not, neither is. A dispatcher delivers it afterwards and records how that
/// went.
/// </summary>
public sealed class OutboxMessage
{
    private const int MaximumErrorLength = 1000;

    private OutboxMessage()
    {
    }

    private OutboxMessage(string type,
        Guid correlationId,
        string payload,
        string? idempotencyKey,
        DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        Type = type;
        CorrelationId = correlationId;
        Payload = payload;
        IdempotencyKey = idempotencyKey;
        CreatedAt = createdAt;
        State = OutboxMessageState.Pending;
        NextAttemptAt = createdAt;
    }

    public Guid Id { get; private set; }

    /// <summary>Which handler the message is for.</summary>
    public string Type { get; private set; } = string.Empty;

    /// <summary>Ties the message, the call it causes, and the evidence it
    /// leaves back to one case.</summary>
    public Guid CorrelationId { get; private set; }

    /// <summary>The message body as JSON, exactly as it was
    /// committed.</summary>
    public string Payload { get; private set; } = string.Empty;

    /// <summary>
    /// The key the receiving system uses to recognise a repeated request, when
    /// the message has one.
    /// It is kept outside the payload as well, so the database can allow only
    /// one message per
    /// type, correlation id and key.
    /// </summary>
    public string? IdempotencyKey { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public OutboxMessageState State { get; private set; }

    public int Attempts { get; private set; }

    /// <summary>The earliest moment the dispatcher may try again.</summary>
    public DateTimeOffset NextAttemptAt { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    public string? LastError { get; private set; }

    public static OutboxMessage Create<T>(string type,
        Guid correlationId,
        T payload,
        DateTimeOffset createdAt,
        string? idempotencyKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(payload);

        return new OutboxMessage(type,
            correlationId,
            JsonSerializer.Serialize(payload),
            idempotencyKey,
            createdAt);
    }

    public T ReadPayload<T>() =>
        JsonSerializer.Deserialize<T>(Payload)
        ?? throw new InvalidOperationException($"Outbox message {Id} has an empty payload.");

    internal void BeginAttempt() => Attempts++;

    internal void MarkProcessed(DateTimeOffset at)
    {
        State = OutboxMessageState.Processed;
        ProcessedAt = at;
    }

    internal void ScheduleRetry(string error,
        DateTimeOffset retryAt)
    {
        LastError = Trim(error);
        NextAttemptAt = retryAt;
    }

    internal void MarkFailed(string error,
        DateTimeOffset at)
    {
        LastError = Trim(error);
        State = OutboxMessageState.Failed;
        ProcessedAt = at;
    }

    /// <summary>
    /// Puts a message whose retries ran out back in the queue, unchanged and
    /// with a fresh set of
    /// attempts, because a person decided to try again. The same message goes
    /// back rather than a
    /// copy, so there is still only one message for its key.
    /// </summary>
    internal void Requeue(DateTimeOffset at)
    {
        if (State != OutboxMessageState.Failed)
        {
            throw new InvalidOperationException($"Outbox message {Id} is {State}; only a failed message " +
                $"is queued again.");
        }

        State = OutboxMessageState.Pending;
        Attempts = 0;
        NextAttemptAt = at;
        ProcessedAt = null;
    }

    private static string Trim(string error) =>
        error.Length <= MaximumErrorLength ? error : error[
            ..MaximumErrorLength
        ];
}

public enum OutboxMessageState
{
    /// <summary>Committed and waiting to be delivered, possibly after an
    /// earlier failed attempt.</summary>
    Pending,

    /// <summary>Delivered, and the handler finished its work.</summary>
    Processed,

    /// <summary>Retries ran out. The handler has been told to give
    /// up.</summary>
    Failed
}
