using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;

namespace NorthglassOnboarding.Web.Background;

/// <summary>
/// Polls the outbox and hands each due message to the <see
/// cref="OutboxDispatcher"/>, one
/// message per scope. The outbox table is the queue, so anything not yet
/// processed when the
/// process stops is still there on the next start.
/// </summary>
internal sealed class OutboxDispatcherWorker(IServiceScopeFactory scopeFactory,
    ILogger<OutboxDispatcherWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                foreach (var messageId in await ListDueAsync(stoppingToken))
                {
                    await DispatchAsync(messageId,
                        stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken
            .IsCancellationRequested)
        {
            // The host is shutting down. Unprocessed messages stay in the
            // outbox.
        }
    }

    private async Task<IReadOnlyList<Guid>> ListDueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();

        return await scope.ServiceProvider
            .GetRequiredService<OutboxDispatcher>()
            .ListDueAsync(cancellationToken);
    }

    private async Task DispatchAsync(Guid messageId,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();

        OutboxMessage? message;
        try
        {
            message = await scope.ServiceProvider
                .GetRequiredService<OutboxDispatcher>()
                .DispatchAsync(messageId,
                    cancellationToken);
        }
        catch (ConcurrentCaseUpdateException exception)
        {
            // Someone else saved the case while the handler worked, so neither
            // the case change nor
            // the attempt was saved. The message is still pending and is
            // dispatched again on the next
            // tick, where the handler asks the registry by key before it
            // creates anything.
            logger.LogWarning(exception,
                (
                    "Outbox message {MessageId} conflicted with another "
                    + "change to its case; it is dispatched again."
                ),
                messageId);
            return;
        }

        if (message is null)
        {
            return;
        }

        if (message.State == OutboxMessageState.Processed)
        {
            logger.LogInformation((
                    "Outbox message {MessageId} ({Type}) for "
                    + "{CorrelationId} processed after {Attempts} "
                    + "attempt(s)."
                ),
                message.Id,
                message.Type,
                message.CorrelationId,
                message.Attempts);
            return;
        }

        logger.LogWarning((
                "Outbox message {MessageId} ({Type}) for {CorrelationId} "
                + "is {State} after {Attempts} attempt(s): {LastError}"
            ),
            message.Id,
            message.Type,
            message.CorrelationId,
            message.State,
            message.Attempts,
            message.LastError);
    }
}
