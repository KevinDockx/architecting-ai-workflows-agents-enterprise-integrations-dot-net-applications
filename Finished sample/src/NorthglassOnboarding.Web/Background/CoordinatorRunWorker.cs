using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Web.Background;

/// <summary>
/// Executes coordinator runs out of band, so pressing "Prepare with
/// coordinator" returns at once.
/// The queue is the run table: a run is recorded as Running when a reviewer
/// starts it, and this
/// service picks it up within a few seconds. A run that was in progress when
/// the application
/// stopped cannot be resumed, because its conversation lived in memory, so it
/// is recorded as
/// interrupted. Nothing it prepared was applied, so the case is unaffected
/// either way.
///
/// A run reaches the coordinator once. When a run this service executed is
/// still Running because
/// even stopping it kept conflicting, later ticks only try to stop it again.
/// </summary>
internal sealed class CoordinatorRunWorker(IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<CoordinatorRunWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>Runs this service executed whose outcome has not been saved
    /// yet.</summary>
    private readonly HashSet<Guid> _executedNotFinished = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var startedAt = timeProvider.GetUtcNow();
        using var timer = new PeriodicTimer(PollInterval);

        try
        {
            await AbandonRunsStartedBeforeAsync(startedAt,
                stoppingToken);

            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                foreach (var run in await ListRunningAsync(stoppingToken))
                {
                    if (_executedNotFinished.Contains(run.RunId))
                    {
                        await StopAsync(run,
                            stoppingToken);
                    }
                    else
                    {
                        await ExecuteAsync(run,
                            stoppingToken);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken
            .IsCancellationRequested)
        {
            // The host is shutting down. A run cut off here is marked
            // interrupted on the next start.
        }
    }

    private async Task AbandonRunsStartedBeforeAsync(DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        foreach (var run in await ListRunningAsync(cancellationToken))
        {
            if (run.StartedAt >= startedAt)
            {
                continue;
            }

            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider
                .GetRequiredService<CasePreparationService>()
                .AbandonAsync(run.CaseId,
                    run.RunId,
                    cancellationToken);

            logger.LogWarning((
                    "Coordinator run {RunId} on case {CaseId} was cut "
                    + "off by a restart and is marked interrupted."
                ),
                run.RunId,
                run.CaseId);
        }
    }

    private async Task<IReadOnlyList<PendingCoordinatorRun>> ListRunningAsync(CancellationToken
        cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider
            .GetRequiredService<CasePreparationService>().ListRunningAsync(cancellationToken);
    }

    private async Task ExecuteAsync(PendingCoordinatorRun run,
        CancellationToken stoppingToken)
    {
        _executedNotFinished.Add(run.RunId);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var status = await scope.ServiceProvider
                .GetRequiredService<CasePreparationService>()
                .ExecuteAsync(run.CaseId,
                    run.RunId,
                    stoppingToken);

            _executedNotFinished.Remove(run.RunId);
            logger.LogInformation("Coordinator run {RunId} on case {CaseId} finished: {Status}.",
                run.RunId,
                run.CaseId,
                status);
        }
        catch (KeyNotFoundException)
        {
            _executedNotFinished.Remove(run.RunId);
            logger.LogInformation("Case {CaseId} no longer exists.",
                run.CaseId);
        }
        catch (ConcurrentCaseUpdateException exception)
        {
            // The case kept changing while the run tried to record its outcome,
            // and while it tried to
            // stop. Nothing from the package was applied. The run is not
            // executed again: the next
            // tick only stops it.
            logger.LogWarning(exception,
                (
                    "Coordinator run {RunId} on case {CaseId} could not "
                    + "save its outcome; it is stopped on the next tick."
                ),
                run.RunId,
                run.CaseId);
        }
    }

    private async Task StopAsync(PendingCoordinatorRun run,
        CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var status = await scope.ServiceProvider
                .GetRequiredService<CasePreparationService>()
                .StopAfterConflictsAsync(run.CaseId,
                    run.RunId,
                    stoppingToken);

            _executedNotFinished.Remove(run.RunId);
            logger.LogWarning((
                    "Coordinator run {RunId} on case {CaseId} is "
                    + "{Status}; its outcome could not be saved."
                ),
                run.RunId,
                run.CaseId,
                status);
        }
        catch (KeyNotFoundException)
        {
            _executedNotFinished.Remove(run.RunId);
            logger.LogInformation("Case {CaseId} no longer exists.",
                run.CaseId);
        }
        catch (ConcurrentCaseUpdateException exception)
        {
            logger.LogWarning(exception,
                (
                    "Coordinator run {RunId} on case {CaseId} could not "
                    + "be stopped yet; it is tried again on the next tick."
                ),
                run.RunId,
                run.CaseId);
        }
    }
}