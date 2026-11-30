namespace NorthglassOnboarding.Application.Outbox;

/// <summary>
/// Delivers committed outbox messages to their handlers, one at a time, and
/// records each
/// attempt on the message. A failed attempt is retried with backoff until the
/// retry policy
/// runs out, and then the handler is told to give up. Nothing loops forever.
///
/// A managed broker such as Azure Service Bus would replace how a message
/// travels from
/// here to its handler, not the outbox that records it. A broker delivers at
/// least once
/// too, so consumers still have to be idempotent.
/// </summary>
public sealed class OutboxDispatcher(IOutbox outbox,
    IEnumerable<IOutboxMessageHandler> handlers,
    OutboxRetryPolicy retryPolicy,
    TimeProvider timeProvider)
{
    public Task<IReadOnlyList<Guid>> ListDueAsync(CancellationToken cancellationToken = default) =>
        outbox.ListDueAsync(timeProvider.GetUtcNow(),
            cancellationToken);

    public async Task<OutboxMessage?> DispatchAsync(Guid messageId,
        CancellationToken cancellationToken = default)
    {
        var message = await outbox.FindAsync(messageId,
            cancellationToken);

        // Already processed or given up: dispatching it again does nothing.
        if (message is not { State: OutboxMessageState.Pending })
        {
            return message;
        }

        var handler = handlers.SingleOrDefault(candidate => candidate.MessageType == message.Type)
            ?? throw new InvalidOperationException($"No handler is registered for outbox message type '" +
                $"{message.Type}'.");

        message.BeginAttempt();
        var result = await handler.HandleAsync(message,
            cancellationToken);
        var now = timeProvider.GetUtcNow();

        if (result.Succeeded)
        {
            message.MarkProcessed(now);
        }
        else if (message.Attempts < retryPolicy.MaxAttempts)
        {
            message.ScheduleRetry(result.Error!,
                now + retryPolicy.DelayAfter(message.Attempts));
        }
        else
        {
            message.MarkFailed(result.Error!,
                now);
            await handler.GiveUpAsync(message,
                cancellationToken);
        }

        // Whatever the handler changed on the case is committed together with
        // the message bookkeeping.
        await outbox.SaveChangesAsync(cancellationToken);

        return message;
    }
}
