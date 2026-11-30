using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Web.Background;

/// <summary>
/// Picks up cases waiting in <see cref="OnboardingStatus.Analyzing"/> and
/// analyses them
/// out of band. A case can wait for days on a reviewer or an approver, so
/// coordination
/// cannot live inside an HTTP request.
///
/// The queue is the case table itself: anything still in Analyzing after a
/// restart is
/// picked up again on the next tick, and the case refuses results it has
/// already seen,
/// so running this more than once over the same case is safe.
///
/// A save conflict never sends a case back to the model. When a case could not
/// even be moved to
/// NeedsAttention because it kept changing, this service remembers the reason
/// and, on later
/// ticks, only tries to stop the case again.
/// </summary>
internal sealed class CaseAnalysisWorker(IServiceScopeFactory scopeFactory,
    ILogger<CaseAnalysisWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>Cases whose model work is done or has failed, but which could
    /// not be stopped yet, and why.</summary>
    private readonly Dictionary<Guid, string> _stopsNotSaved = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                foreach (var caseId in await FindWaitingCasesAsync(stoppingToken))
                {
                    if (_stopsNotSaved.TryGetValue(caseId,
                        out var reason))
                    {
                        await FlagForAttentionAsync(caseId,
                            reason,
                            stoppingToken);
                    }
                    else
                    {
                        await AnalyzeAsync(caseId,
                            stoppingToken);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The host is shutting down. Whatever is still in Analyzing is
            // picked up on the next start.
        }
    }

    private async Task<IReadOnlyList<Guid>> FindWaitingCasesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();

        return await scope.ServiceProvider
            .GetRequiredService<OnboardingCaseService>()
            .ListCaseIdsByStatusAsync(OnboardingStatus.Analyzing,
                cancellationToken);
    }

    private async Task AnalyzeAsync(Guid caseId,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();

            // Resolving the analysis service is what builds the chat client, so
            // a missing
            // Foundry setting surfaces here rather than at application startup.
            var analysis = scope.ServiceProvider
                .GetRequiredService<CaseAnalysisService>();
            var summary = await analysis.AnalyzeAsync(caseId,
                cancellationToken);

            logger.LogInformation((
                    "Analysed case {CaseId}: {Applied} applied, "
                    + "{Rejected} rejected, {Duplicate} duplicate, "
                ) +
                (
                    "{Stale} stale, {Exceptions} exception(s). The case "
                    + "is now {Status}."
                ),
                caseId,
                summary.Applied,
                summary.Rejected,
                summary.Duplicate,
                summary.Stale,
                summary.Exceptions,
                summary.Status);
        }
        catch (DocumentAnalysisUnavailableException exception)
        {
            logger.LogError(exception,
                "Document analysis is unavailable for case {CaseId}.",
                caseId);
            await FlagForAttentionAsync(caseId,
                exception.Message,
                cancellationToken);
        }
        catch (InvalidOnboardingTransitionException exception)
        {
            // Somebody moved the case between the query and the analysis. The
            // case owns
            // its state, so the analysis stands down.
            logger.LogInformation(exception,
                "Case {CaseId} moved on before its analysis finished.",
                caseId);
        }
        catch (ConcurrentCaseUpdateException exception)
        {
            // The results could not be saved, and the case could not be stopped
            // either. Nothing was
            // saved. The model is not asked again: later ticks only try to stop
            // the case.
            _stopsNotSaved[
                caseId
            ] = CaseAnalysisService.ResultsNotSavedReason;
            logger.LogWarning(exception,
                (
                    "Case {CaseId} kept changing; its analysis results "
                    + "were not saved and it is stopped on the next tick."
                ),
                caseId);
        }
        catch (KeyNotFoundException)
        {
            logger.LogInformation("Case {CaseId} no longer exists.",
                caseId);
        }
    }

    private async Task FlagForAttentionAsync(Guid caseId,
        string reason,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider
                .GetRequiredService<OnboardingCaseService>()
                .FlagForAttentionAsync(caseId,
                    reason,
                    cancellationToken);

            _stopsNotSaved.Remove(caseId);
        }
        catch (InvalidOnboardingTransitionException exception)
        {
            _stopsNotSaved.Remove(caseId);
            logger.LogInformation(exception,
                "Case {CaseId} had already moved on, so it was not flagged.",
                caseId);
        }
        catch (ConcurrentCaseUpdateException exception)
        {
            _stopsNotSaved[
                caseId
            ] = reason;
            logger.LogWarning(exception,
                (
                    "Case {CaseId} changed while it was being flagged; "
                    + "flagging is tried again, the analysis is not."
                ),
                caseId);
        }
        catch (KeyNotFoundException)
        {
            _stopsNotSaved.Remove(caseId);
            logger.LogInformation("Case {CaseId} no longer exists.",
                caseId);
        }
    }
}