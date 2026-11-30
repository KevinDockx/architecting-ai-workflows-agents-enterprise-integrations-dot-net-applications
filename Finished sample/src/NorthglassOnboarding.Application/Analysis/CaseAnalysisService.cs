using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Rules;

namespace NorthglassOnboarding.Application.Analysis;

/// <summary>
/// Runs document analysis for one case: ask the model about each document,
/// validate
/// what comes back, offer it to the case, then run the deterministic rules and
/// hand
/// the case to a person. Nothing here decides anything about the onboarding
/// itself.
/// If another writer saved the case while the model was working, for example a
/// capability
/// call that recorded evidence, the results are offered again to the case as it
/// is stored now,
/// without asking the model a second time. When the case keeps changing,
/// applying stops after
/// <see cref="CaseConcurrency.MaxAttempts"/> conflicts and the case goes to
/// NeedsAttention, so
/// a person decides whether to run the analysis again. A save conflict never
/// costs a model call.
/// </summary>
public sealed class CaseAnalysisService(IOnboardingCaseRepository cases,
    IDocumentAnalyzer analyzer,
    CaseRuleEvaluator rules,
    TimeProvider timeProvider)
{
    /// <summary>Why a case stopped when its analysis results could not be
    /// saved.</summary>
    public static readonly string ResultsNotSavedReason =
        $"The analysis results could not be saved, because the case was changed by someone else " +
            $"{CaseConcurrency.MaxAttempts} times " +
        (
            "while they were being applied. Nothing was applied, and the "
            + "model was not asked again. "
        ) +
        "Run the analysis again, or review the case manually.";

    public async Task<CaseAnalysisSummary> AnalyzeAsync(Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var onboardingCase = await cases.FindAsync(caseId,
            cancellationToken)
            ?? throw new KeyNotFoundException($"Onboarding case '{caseId}' was not found.");

        if (onboardingCase.Status != OnboardingStatus.Analyzing)
        {
            return CaseAnalysisSummary.NotWaiting(onboardingCase.Status);
        }

        // Every result produced in this pass is stamped with the version the
        // case is on
        // now, which is what lets the case refuse a result that arrives after
        // it moved on.
        var analysedVersion = onboardingCase.Version;
        var results = new List<AnalysisResultRecord>();

        foreach (var document in onboardingCase.Documents.OrderBy(document => document.DocumentType))
        {
            var produced = await analyzer.AnalyzeAsync(new DocumentAnalysisRequest(document.Id,
                document.DocumentType,
                document.FileName,
                document.TextContent),
                cancellationToken);

            var validation = AnalysisResultValidator.Validate(produced);

            results.Add(new AnalysisResultRecord(AnalysisResultRecord.IdFor(document.Id,
                analysedVersion),
                document.Id,
                analysedVersion,
                produced.ModelId,
                produced.ProducedAt,
                validation.Facts,
                validation.RejectionReason));
        }

        try
        {
            return await CaseConcurrency.RetryAsync(async () =>
            {
                // The first attempt gets the case this unit of work already
                // holds. After a conflict the
                // unit of work was discarded, so the case comes from the
                // database as it is stored now.
                var current = await FindAsync(caseId,
                    cancellationToken);

                return current.Status == OnboardingStatus.Analyzing
                    ? await CompleteAsync(current,
                        results,
                        cancellationToken)
                    : CaseAnalysisSummary.NotWaiting(current.Status);
            });
        }
        catch (ConcurrentCaseUpdateException)
        {
            // The results stay unapplied rather than being produced again.
            return await StopAsync(caseId,
                cancellationToken);
        }
    }

    private async Task<CaseAnalysisSummary> CompleteAsync(OnboardingCase onboardingCase,
        IReadOnlyList<AnalysisResultRecord> results,
        CancellationToken cancellationToken)
    {
        var outcomes = results
            .Select(result => onboardingCase.RecordAnalysisResult(result,
                timeProvider.GetUtcNow()))
            .ToList();

        var findings = await rules.EvaluateAsync(onboardingCase,
            cancellationToken);

        onboardingCase.CompleteAnalysis(findings,
            timeProvider.GetUtcNow());
        await cases.SaveChangesAsync(cancellationToken);

        return new CaseAnalysisSummary(Ran: true,
            Status: onboardingCase.Status,
            Applied: outcomes.Count(outcome => outcome == AnalysisOutcome.Applied),
            Rejected: outcomes.Count(outcome => outcome == AnalysisOutcome.Rejected),
            Stale: outcomes.Count(outcome => outcome == AnalysisOutcome.Stale),
            Duplicate: outcomes.Count(outcome => outcome == AnalysisOutcome.Duplicate),
            Exceptions: findings.Count);
    }

    /// <summary>
    /// Moves a case still waiting for its analysis to NeedsAttention with <see
    /// cref="ResultsNotSavedReason"/>.
    /// Stopping is itself a save, so it gets the same bounded retries; if even
    /// that keeps conflicting,
    /// <see cref="ConcurrentCaseUpdateException"/> reaches the caller, which
    /// must not analyse the case again.
    /// </summary>
    public Task<CaseAnalysisSummary> StopAsync(Guid caseId,
        CancellationToken cancellationToken = default) =>
        CaseConcurrency.RetryAsync(async () =>
        {
            var current = await FindAsync(caseId,
                cancellationToken);
            if (current.Status != OnboardingStatus.Analyzing)
            {
                return CaseAnalysisSummary.NotWaiting(current.Status);
            }

            current.FlagForAttention(ResultsNotSavedReason,
                timeProvider.GetUtcNow());
            await cases.SaveChangesAsync(cancellationToken);

            return CaseAnalysisSummary.NotSaved(current.Status);
        });

    private async Task<OnboardingCase> FindAsync(Guid caseId,
        CancellationToken cancellationToken) =>
        await cases.FindAsync(caseId,
            cancellationToken)
            ?? throw new KeyNotFoundException($"Onboarding case '{caseId}' was not found.");
}

public sealed record CaseAnalysisSummary(bool Ran,
    OnboardingStatus Status,
    int Applied,
    int Rejected,
    int Stale,
    int Duplicate,
    int Exceptions)
{
    public static CaseAnalysisSummary NotWaiting(OnboardingStatus status) => new(false,
        status,
        0,
        0,
        0,
        0,
        0);

    /// <summary>The model ran, but its results could not be saved, so nothing
    /// was applied.</summary>
    public static CaseAnalysisSummary NotSaved(OnboardingStatus status) => new(true,
        status,
        0,
        0,
        0,
        0,
        0);
}