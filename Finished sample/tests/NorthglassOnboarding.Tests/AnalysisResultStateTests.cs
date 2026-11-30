using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// The case owns its state, so it decides what to do with a result that reaches
/// it.
/// </summary>
public class AnalysisResultStateTests
{
    private static readonly DateTimeOffset At = new(2026,
        10,
        2,
        9,
        0,
        0,
        TimeSpan.Zero);

    [Fact]
    public void StaleResult_IsRecordedAsEvidenceButNotApplied()
    {
        var onboardingCase = QueuedCase();
        var documentId = onboardingCase.Documents.First().Id;

        // The analysis started on version 2, but the case moved on while it was
        // running.
        var producedForVersion = onboardingCase.Version;
        onboardingCase.CompleteAnalysis([],
            At);
        onboardingCase.BeginAnalysis(At);

        Assert.NotEqual(producedForVersion,
            onboardingCase.Version);

        var outcome = onboardingCase.RecordAnalysisResult(ResultFor(documentId,
            producedForVersion,
            [new ProposedFact(CandidateFactType.DailyRate,
                "950")]),
            At);

        Assert.Equal(AnalysisOutcome.Stale,
            outcome);
        Assert.Empty(onboardingCase.CandidateFacts);

        var run = Assert.Single(onboardingCase.AnalysisRuns);
        Assert.Equal(AnalysisOutcome.Stale,
            run.Outcome);
        Assert.Equal(producedForVersion,
            run.ProducedForVersion);
        Assert.Equal(onboardingCase.Version,
            run.CaseVersion);
        Assert.Contains("version",
            run.Detail);
    }

    [Fact]
    public void DuplicateResult_IsIgnored()
    {
        var onboardingCase = QueuedCase();
        var documentId = onboardingCase.Documents.First().Id;
        var result = ResultFor(documentId,
            onboardingCase.Version,
            [new ProposedFact(CandidateFactType.DailyRate,
                "950")]);

        Assert.Equal(AnalysisOutcome.Applied,
            onboardingCase.RecordAnalysisResult(result,
                At));
        Assert.Equal(AnalysisOutcome.Duplicate,
            onboardingCase.RecordAnalysisResult(result,
                At));

        Assert.Single(onboardingCase.CandidateFacts);
        Assert.Single(onboardingCase.AnalysisRuns);
    }

    [Fact]
    public void RecordingAResult_DoesNotChangeTheCaseVersion()
    {
        var onboardingCase = QueuedCase();
        var version = onboardingCase.Version;

        onboardingCase.RecordAnalysisResult(ResultFor(onboardingCase.Documents.First().Id,
            version,
            [new ProposedFact(CandidateFactType.StatedRole,
                "Senior .NET Engineer")]),
            At);

        // Evidence is not a state change, so results for other documents in the
        // same pass
        // are not invalidated by the one before them.
        Assert.Equal(version,
            onboardingCase.Version);
        Assert.Equal(OnboardingStatus.Analyzing,
            onboardingCase.Status);
    }

    [Fact]
    public void
        AnUnusableResult_LeavesTheCaseNeedingReviewWithTheReasonRecorded()
    {
        var onboardingCase = QueuedCase();

        var outcome = onboardingCase.RecordAnalysisResult(new AnalysisResultRecord(
            AnalysisResultRecord.IdFor(onboardingCase.Documents.First().Id,
                onboardingCase.Version),
            onboardingCase.Documents.First().Id,
            onboardingCase.Version,
            "fake-analysis-model",
            At,
            [],
            "The analysis result contained no extracted values."),
            At);

        onboardingCase.CompleteAnalysis([],
            At);

        Assert.Equal(AnalysisOutcome.Rejected,
            outcome);
        Assert.Equal(OnboardingStatus.NeedsReview,
            onboardingCase.Status);
        Assert.Empty(onboardingCase.CandidateFacts);
        Assert.Equal("The analysis result contained no extracted values.",
            Assert.Single(onboardingCase.AnalysisRuns).Detail);
    }

    [Fact]
    public void AcceptingACaseThatIsStillBeingAnalysed_IsRejected()
    {
        var onboardingCase = QueuedCase();

        var exception = Assert.Throws<InvalidOnboardingTransitionException>(() => onboardingCase.Accept(
            "Dana Okafor (operations)",
            null,
            At));

        Assert.Equal(OnboardingStatus.Analyzing,
            exception.Status);
        Assert.Equal(OnboardingStatus.Analyzing,
            onboardingCase.Status);
    }

    [Fact]
    public void FlagForAttention_StopsTheCaseAndRecordsWhy()
    {
        var onboardingCase = QueuedCase();

        onboardingCase.FlagForAttention((
                "Document analysis is not configured: 'Foundry:Endpoint' "
                + "has no value."
            ),
            At);

        Assert.Equal(OnboardingStatus.NeedsAttention,
            onboardingCase.Status);
        var recorded = Assert.Single(onboardingCase.Exceptions);
        Assert.Equal(OnboardingCase.AnalysisUnavailableRuleId,
            recorded.RuleId);
        Assert.Equal(CaseExceptionSeverity.Blocking,
            recorded.Severity);
        Assert.Contains("Foundry:Endpoint",
            recorded.Description);

        // Nothing retries on its own; a person asks for the analysis again.
        onboardingCase.BeginAnalysis(At);
        Assert.Equal(OnboardingStatus.Analyzing,
            onboardingCase.Status);
        Assert.Empty(onboardingCase.Exceptions);
    }

    private static OnboardingCase QueuedCase()
    {
        var onboardingCase = OnboardingCase.Submit("ONB-2026-0001",
            TestRequests.ThreeDocumentRequest(),
            TestCallerContext.EngagementManager.Name,
            At);
        onboardingCase.BeginAnalysis(At);

        return onboardingCase;
    }

    private static AnalysisResultRecord ResultFor(Guid documentId,
        int version,
        IReadOnlyList<ProposedFact> facts) =>
        new(AnalysisResultRecord.IdFor(documentId,
            version),
            documentId,
            version,
            "fake-analysis-model",
            At,
            facts,
            RejectionReason: null);
}
