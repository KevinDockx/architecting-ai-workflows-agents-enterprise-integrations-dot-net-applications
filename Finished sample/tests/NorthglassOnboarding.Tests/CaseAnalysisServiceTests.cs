using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// The analysis path end to end, with a fake model behind the real analyzer.
/// </summary>
public class CaseAnalysisServiceTests
{
    [Fact]
    public async Task ValidAnalysis_ProducesCandidateFactsWithProvenance()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await QueueCaseAsync(harness);

        await using (var context = harness.CreateContext())
        {
            var summary = await harness
                .CreateAnalysisService(context,
                    new FakeChatClient(CannedAnalyses.ForMismatchCase()))
                    .AnalyzeAsync(caseId);

            Assert.True(summary.Ran);
            Assert.Equal(3,
                summary.Applied);
            Assert.Equal(0,
                summary.Rejected);
        }

        await using var readContext = harness.CreateContext();
        var reloaded = await harness.CreateService(readContext).FindCaseAsync(caseId);

        Assert.NotNull(reloaded);
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);

        var rate = Assert.Single(reloaded.CandidateFacts,
            fact => fact.FactType == CandidateFactType.DailyRate);
        Assert.Equal("950",
            rate.Value);

        // Provenance: which model, when, from which document, for which
        // version.
        Assert.Equal(FakeChatClient.ModelId,
            rate.ModelId);
        Assert.Equal(harness.Time.GetUtcNow(),
            rate.ProposedAt);
        Assert.Equal(2,
            rate.CaseVersion);
        Assert.Contains(reloaded.Documents,
            document =>
            document.Id == rate.SupportingDocumentId && document.DocumentType
                == DocumentType.StatementOfWork);

        Assert.All(reloaded.CandidateFacts,
            fact => Assert.Equal(FakeChatClient.ModelId,
                fact.ModelId));
        Assert.Equal(3,
            reloaded.AnalysisRuns.Count);
        Assert.All(reloaded.AnalysisRuns,
            run => Assert.Equal(AnalysisOutcome.Applied,
                run.Outcome));
    }

    [Fact]
    public async Task
        Analysis_RecordsModelAnalysisAsTheSource_WithTheModelAsProposer()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await QueueCaseAsync(harness);

        await using (var context = harness.CreateContext())
        {
            await harness
                .CreateAnalysisService(context,
                    new FakeChatClient(CannedAnalyses.ForMismatchCase()))
                    .AnalyzeAsync(caseId);
        }

        await using var readContext = harness.CreateContext();
        var reloaded = await harness.CreateService(readContext).FindCaseAsync(caseId);

        Assert.NotNull(reloaded);
        Assert.NotEmpty(reloaded.CandidateFacts);
        Assert.All(reloaded.CandidateFacts,
            fact =>
        {
            Assert.Equal(CandidateFactSource.ModelAnalysis,
                fact.Source);
            Assert.Equal(FakeChatClient.ModelId,
                fact.ProposedBy);
            Assert.Equal(FakeChatClient.ModelId,
                fact.ModelId);
        });
    }

    [Fact]
    public async Task Analysis_NeverOverwritesSubmittedValues()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await QueueCaseAsync(harness);

        await using (var context = harness.CreateContext())
        {
            await harness
                .CreateAnalysisService(context,
                    new FakeChatClient(CannedAnalyses.ForMismatchCase()))
                    .AnalyzeAsync(caseId);
        }

        await using var readContext = harness.CreateContext();
        var reloaded = await harness.CreateService(readContext).FindCaseAsync(caseId);

        Assert.NotNull(reloaded);

        // The model proposed 950. The engagement manager submitted 850, and
        // that is what
        // the case still says.
        Assert.Equal(850m,
            reloaded.AgreedRate);
        Assert.Equal("Senior .NET Engineer",
            reloaded.ProposedRole);
        Assert.Equal(new DateOnly(2026,
            11,
            2),
            reloaded.StartDate);
        Assert.Equal(new DateOnly(2027,
            3,
            31),
            reloaded.EndDate);
        Assert.Contains(reloaded.CandidateFacts,
            fact =>
            fact.FactType == CandidateFactType.DailyRate && fact.Value == "950");
    }

    [Fact]
    public async Task MalformedResponse_IsRejectedAndTheCaseGoesToNeedsReview()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await QueueCaseAsync(harness);

        await using (var context = harness.CreateContext())
        {
            var summary = await harness
                .CreateAnalysisService(context,
                    new FakeChatClient(CannedAnalyses.Always(CannedAnalyses.Malformed)))
                    .AnalyzeAsync(caseId);

            Assert.Equal(0,
                summary.Applied);
            Assert.Equal(3,
                summary.Rejected);
        }

        await using var readContext = harness.CreateContext();
        var reloaded = await harness.CreateService(readContext).FindCaseAsync(caseId);

        Assert.NotNull(reloaded);
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);
        Assert.Empty(reloaded.CandidateFacts);

        // The reason is recorded as evidence instead of being retried or
        // guessed at.
        Assert.All(reloaded.AnalysisRuns,
            run =>
        {
            Assert.Equal(AnalysisOutcome.Rejected,
                run.Outcome);
            Assert.Equal("The model response could not be read as the analysis contract.",
                run.Detail);
        });
    }

    [Fact]
    public async Task IncompleteResponse_IsRejected()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await QueueCaseAsync(harness);

        await using (var context = harness.CreateContext())
        {
            var summary = await harness
                .CreateAnalysisService(context,
                    new FakeChatClient(CannedAnalyses.Always(CannedAnalyses.Incomplete)))
                    .AnalyzeAsync(caseId);

            Assert.Equal(3,
                summary.Rejected);
        }

        await using var readContext = harness.CreateContext();
        var reloaded = await harness.CreateService(readContext).FindCaseAsync(caseId);

        Assert.NotNull(reloaded);
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);
        Assert.Empty(reloaded.CandidateFacts);
        Assert.All(reloaded.AnalysisRuns,
            run =>
            Assert.Equal("The analysis result contained no extracted values.",
                run.Detail));
    }

    [Fact]
    public async Task RunningTheAnalysisTwice_IsIdempotent()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await QueueCaseAsync(harness);

        await using (var context = harness.CreateContext())
        {
            await harness
                .CreateAnalysisService(context,
                    new FakeChatClient(CannedAnalyses.ForMismatchCase()))
                    .AnalyzeAsync(caseId);
        }

        int factCount;
        int exceptionCount;
        await using (var context = harness.CreateContext())
        {
            var reloaded = await harness.CreateService(context).FindCaseAsync(caseId);
            factCount = reloaded!.CandidateFacts.Count;
            exceptionCount = reloaded.Exceptions.Count;
            Assert.Equal(3,
                reloaded.AnalysisRuns.Count);
        }

        // The case is no longer waiting, so the next pass of the background
        // service
        // leaves it alone. That is what makes the worker safe to run on a
        // timer.
        await using (var context = harness.CreateContext())
        {
            var summary = await harness
                .CreateAnalysisService(context,
                    new FakeChatClient(CannedAnalyses.ForMismatchCase()))
                    .AnalyzeAsync(caseId);

            Assert.False(summary.Ran);
            Assert.Equal(OnboardingStatus.NeedsReview,
                summary.Status);
        }

        // Asking for a fresh analysis replaces the proposals rather than adding
        // to them,
        // while the record of what the case has seen keeps growing.
        await using (var context = harness.CreateContext())
        {
            await harness.CreateService(context).QueueForAnalysisAsync(caseId);
        }

        await using (var context = harness.CreateContext())
        {
            var summary = await harness
                .CreateAnalysisService(context,
                    new FakeChatClient(CannedAnalyses.ForMismatchCase()))
                    .AnalyzeAsync(caseId);

            Assert.True(summary.Ran);
            Assert.Equal(3,
                summary.Applied);
        }

        await using var finalContext = harness.CreateContext();
        var final = await harness.CreateService(finalContext).FindCaseAsync(caseId);

        Assert.NotNull(final);
        Assert.Equal(factCount,
            final.CandidateFacts.Count);
        Assert.Equal(exceptionCount,
            final.Exceptions.Count);
        Assert.Equal(6,
            final.AnalysisRuns.Count);
    }

    [Fact]
    public async Task ListCaseIdsByStatusAsync_FindsTheCasesWaitingForAnalysis()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await QueueCaseAsync(harness);

        await using var context = harness.CreateContext();
        var waiting = await harness.CreateService(context).ListCaseIdsByStatusAsync(OnboardingStatus
            .Analyzing);

        Assert.Equal([caseId],
            waiting);
    }

    private static async Task<Guid> QueueCaseAsync(OnboardingTestHarness harness)
    {
        await using var context = harness.CreateContext();
        var submitted = await harness.CreateService(context).SubmitForAnalysisAsync(TestRequests
            .ThreeDocumentRequest());

        Assert.Equal(OnboardingStatus.Analyzing,
            submitted.Status);
        Assert.Equal(2,
            submitted.Version);

        return submitted.Id;
    }
}
