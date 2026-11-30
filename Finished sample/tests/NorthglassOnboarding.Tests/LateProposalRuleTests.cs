using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Rules;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// A candidate fact that arrives while the case is in review must not slip past
/// the rules that
/// already ran, or past a reviewer's resolution. Recording it runs the rules
/// again in the same unit
/// of work, through the same evaluator analysis and manual review use, and
/// merges the findings: an
/// exception found again keeps its resolution, a new or changed one is open,
/// and nothing a person
/// has not resolved is cleared.
/// </summary>
public class LateProposalRuleTests
{
    private const string CoverageRuleId = "INSURANCE-COVERAGE";
    private const string RateRuleId = "RATE-MAXIMUM";

    [Fact]
    public async Task
        AnEarlyInsuranceExpiry_AfterTheInsuranceWasConfirmed_RaisesABlockingException_AndAcceptIsRefused()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await CreateConfirmedCleanCaseAsync(harness);

        await ProposeAsync(harness,
            caseId,
            "InsuranceCertificate",
            "InsuranceExpiryDate",
            "2026-12-31");

        var reloaded = await harness.ReloadAsync(caseId);

        var coverage = Assert.Single(reloaded.Exceptions,
            caseException => caseException.RuleId == CoverageRuleId);
        Assert.True(coverage.IsOpenAndBlocking);
        Assert.Equal("2026-12-31",
            coverage.FoundValue);

        // The confirmation the reviewer gave stays on record, but it confirmed
        // a different date.
        var confirmed = Assert.Single(reloaded.Exceptions,
            caseException => caseException.RuleId
                == InsuranceValidThroughEngagementRule.UnconfirmedRuleId);
        Assert.True(confirmed.IsResolved);

        Assert.EndsWith("The rules ran again: raised INSURANCE-COVERAGE (Blocking).",
            LastAttempt(reloaded).Detail);

        var refusal = await AcceptAsync(harness,
            caseId);
        Assert.Contains(CoverageRuleId,
            refusal.Message);

        var after = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            after.Status);
        Assert.Empty(after.Approvals);
        Assert.Empty(harness.ApprovalPlatform.Requests);
    }

    [Fact]
    public async Task
        ARateAboveTheMaximum_AfterTheInsuranceWasConfirmed_RaisesABlockingException_AndAcceptIsRefused()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await CreateConfirmedCleanCaseAsync(harness);

        await ProposeAsync(harness,
            caseId,
            "StatementOfWork",
            "DailyRate",
            "1200");

        var reloaded = await harness.ReloadAsync(caseId);

        var rate = Assert.Single(reloaded.Exceptions,
            caseException => caseException.RuleId == RateRuleId);
        Assert.True(rate.IsOpenAndBlocking);
        Assert.Equal("1200",
            rate.FoundValue);
        Assert.Equal("850",
            rate.SubmittedValue);

        var refusal = await AcceptAsync(harness,
            caseId);
        Assert.Contains(RateRuleId,
            refusal.Message);
        Assert.Equal(OnboardingStatus.NeedsReview,
            (await harness.ReloadAsync(caseId)).Status);
    }

    [Fact]
    public async Task
        TheSameValuesProposedAgain_DoNotReopenWhatAReviewerResolved()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await CreateConfirmedCleanCaseAsync(harness);

        await ProposeAsync(harness,
            caseId,
            "StatementOfWork",
            "DailyRate",
            "1200");
        var rate = Assert.Single((await harness.ReloadAsync(caseId)).Exceptions,
            caseException => caseException.RuleId == RateRuleId);
        await ResolveAsync(harness,
            caseId,
            rate.Id,
            "Finance agreed 1200 for this engagement in writing.");
        var before = await harness.ReloadAsync(caseId);

        // The same rate, and the insurance date the reviewer already confirmed,
        // proposed again.
        await ProposeAsync(harness,
            caseId,
            "StatementOfWork",
            "DailyRate",
            "1200");
        await ProposeAsync(harness,
            caseId,
            "InsuranceCertificate",
            "InsuranceExpiryDate",
            "2027-06-30");

        var after = await harness.ReloadAsync(caseId);

        Assert.Equal(before.Exceptions.Select(caseException => (caseException.Id, caseException.ResolvedBy,
                    caseException.Resolution)).Order(),
            after.Exceptions.Select(caseException => (caseException.Id, caseException.ResolvedBy,
                    caseException.Resolution)).Order());
        Assert.DoesNotContain(after.Exceptions,
            caseException => caseException.IsOpenAndBlocking);
        Assert.EndsWith("The rules ran again: no new exception.",
            LastAttempt(after).Detail);

        await using (var context = harness.CreateContext())
        {
            await harness.CreateService(context).AcceptAsync(caseId,
                "Rate agreed, insurance confirmed.");
        }

        Assert.Equal(OnboardingStatus.AwaitingApproval,
            (await harness.ReloadAsync(caseId)).Status);
    }

    [Fact]
    public async Task
        AResolution_DoesNotCarryOver_ToAFindingWhoseValuesChanged()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await CreateCaseInManualReviewAsync(harness);

        // No date was proposed, and the reviewer confirmed the certificate
        // anyway.
        var unconfirmed = Assert.Single((await harness.ReloadAsync(caseId)).Exceptions);
        Assert.Null(unconfirmed.FoundValue);
        await ResolveAsync(harness,
            caseId,
            unconfirmed.Id,
            "Certificate checked: covers through 2027-06-30.");

        // A date arrives later. It is after the end date, but nobody has
        // compared it with the certificate.
        await ProposeAsync(harness,
            caseId,
            "InsuranceCertificate",
            "InsuranceExpiryDate",
            "2027-06-30");

        var reloaded = await harness.ReloadAsync(caseId);

        Assert.Equal(2,
            reloaded.Exceptions.Count);
        Assert.True(Assert.Single(reloaded.Exceptions,
            caseException => caseException.Id == unconfirmed.Id).IsResolved);
        var reopened = Assert.Single(reloaded.Exceptions,
            caseException => caseException.Id != unconfirmed.Id);
        Assert.Equal(InsuranceValidThroughEngagementRule.UnconfirmedRuleId,
            reopened.RuleId);
        Assert.Equal("2027-06-30",
            reopened.FoundValue);
        Assert.True(reopened.IsOpenAndBlocking);

        var refusal = await AcceptAsync(harness,
            caseId);
        Assert.Contains(InsuranceValidThroughEngagementRule.UnconfirmedRuleId,
            refusal.Message);
    }

    [Fact]
    public async Task
        AnOpenException_TheRulesNoLongerFind_StaysOpen_AndIsReported()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await CreateCaseInManualReviewAsync(harness);
        var unconfirmed = Assert.Single((await harness.ReloadAsync(caseId)).Exceptions);

        await ProposeAsync(harness,
            caseId,
            "InsuranceCertificate",
            "InsuranceExpiryDate",
            "2026-12-31");

        var reloaded = await harness.ReloadAsync(caseId);

        // The rules now raise the coverage exception instead, but nobody
        // resolved the first one.
        Assert.True(Assert.Single(reloaded.Exceptions,
            caseException => caseException.RuleId == CoverageRuleId).IsOpenAndBlocking);
        Assert.True(Assert.Single(reloaded.Exceptions,
            caseException => caseException.Id == unconfirmed.Id).IsOpenAndBlocking);
        Assert.EndsWith("The rules ran again: raised INSURANCE-COVERAGE (Blocking); " +
            (
                "no longer found but still open until a reviewer "
                + "resolves it: INSURANCE-UNCONFIRMED."
            ),
            LastAttempt(reloaded).Detail);

        // Still a proposal: the case is where it was.
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);
    }

    [Fact]
    public async Task
        AProposalWhileAnalyzing_IsLeftToTheAnalysis_WhichRunsTheRulesWhenItCompletes()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();

        Guid caseId;
        await using (var context = harness.CreateContext())
        {
            caseId = (await harness.CreateService(context,
                TestCallerContext.EngagementManager)
                .SubmitForAnalysisAsync(TestRequests.ThreeDocumentRequest())).Id;
        }

        await ProposeAsync(harness,
            caseId,
            "StatementOfWork",
            "DailyRate",
            "1200");
        Assert.Empty((await harness.ReloadAsync(caseId)).Exceptions);

        await using (var context = harness.CreateContext())
        {
            await harness.CreateAnalysisService(context,
                new FakeChatClient(CannedAnalyses.ForCleanCase())).AnalyzeAsync(caseId);
        }

        var analysed = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            analysed.Status);
        Assert.Contains(analysed.Exceptions,
            caseException => caseException.RuleId == RateRuleId && caseException
                .FoundValue == "1200");
    }

    /// <summary>A clean case after analysis, with its insurance confirmed, so
    /// it could be accepted as it stands.</summary>
    private static async Task<Guid> CreateConfirmedCleanCaseAsync(OnboardingTestHarness harness)
    {
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());
        await harness.ConfirmInsuranceAsync(caseId);
        Assert.DoesNotContain((await harness.ReloadAsync(caseId)).Exceptions,
            caseException => caseException.IsOpenAndBlocking);
        return caseId;
    }

    /// <summary>A case in review that no model has read, so the only finding is
    /// the unconfirmed insurance.</summary>
    private static async Task<Guid> CreateCaseInManualReviewAsync(OnboardingTestHarness harness)
    {
        await using var context = harness.CreateContext();
        var service = harness.CreateService(context);
        var caseId = (await service.SubmitAsync(TestRequests.ThreeDocumentRequest())).Id;
        await service.BeginReviewAsync(caseId);
        return caseId;
    }

    private static async Task ProposeAsync(OnboardingTestHarness harness,
        Guid caseId,
        string documentType,
        string field,
        string value)
    {
        harness.Time.Advance(TimeSpan.FromMinutes(1));

        await using var context = harness.CreateContext();
        var registry = harness.CreateCapabilityRegistry(context,
            TestCallerContext.OperationsReviewer);
        var result = CapabilityCalls.Parse(await registry.InvokeAsync(CapabilityNames
            .RecordAnalysisProposal,
            CapabilityCalls.Arguments(caseId,
                documentType: documentType,
                field: field,
                value: value)));

        Assert.Equal("Completed",
            result.GetProperty("outcome").GetString());
    }

    private static async Task ResolveAsync(OnboardingTestHarness harness,
        Guid caseId,
        Guid exceptionId,
        string reason)
    {
        await using var context = harness.CreateContext();
        await harness.CreateService(context).ResolveExceptionAsync(caseId,
            exceptionId,
            reason);
    }

    private static async Task<DecisionRefusedException> AcceptAsync(OnboardingTestHarness harness,
        Guid caseId)
    {
        await using var context = harness.CreateContext();
        return await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.CreateService(context)
            .AcceptAsync(
            caseId,
            "Looks fine."));
    }

    private static CapabilityAttempt LastAttempt(OnboardingCase onboardingCase) =>
        onboardingCase.CapabilityAttempts
            .Where(attempt => attempt.Capability == CapabilityNames
                    .RecordAnalysisProposal)
            .MaxBy(attempt => attempt.AttemptedAt)!;
}