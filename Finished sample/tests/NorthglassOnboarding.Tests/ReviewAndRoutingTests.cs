using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Rules;

namespace NorthglassOnboarding.Tests;

/// <summary>Review is not approval, and every exception is routed to an owner
/// by an explicit table.</summary>
public class ReviewAndRoutingTests
{
    private const string Reviewer = OnboardingTestHarness.Reviewer;

    [Fact]
    public async Task
        AcceptingAReview_WithAnUnresolvedBlockingException_IsRefused()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());

        var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.AcceptAsync(caseId));

        Assert.Contains("RATE-MAXIMUM",
            refusal.Message);
        Assert.Contains("INSURANCE-COVERAGE",
            refusal.Message);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);
        Assert.DoesNotContain(reloaded.Decisions,
            decision => decision.Outcome == DecisionOutcome.Accepted);
        Assert.Empty(reloaded.Approvals);
        Assert.Empty(harness.ApprovalPlatform.Requests);
    }

    [Fact]
    public async Task
        ResolvingEveryBlockingException_WithAReason_AllowsAcceptance()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());
        var exceptions = (await harness.ReloadAsync(caseId)).Exceptions;
        var rate = exceptions.Single(e => e.RuleId == "RATE-MAXIMUM");
        var insurance = exceptions.Single(e => e.RuleId == "INSURANCE-COVERAGE");

        await Assert.ThrowsAsync<ArgumentException>(() => ResolveAsync(harness,
            caseId,
            rate.Id,
            "  "));

        await ResolveAsync(harness,
            caseId,
            rate.Id,
            "Rate confirmed with the engagement manager at 950.");
        await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.AcceptAsync(caseId));

        await ResolveAsync(harness,
            caseId,
            insurance.Id,
            "Renewed certificate to 2027-06-30 received by email.");
        await harness.AcceptAsync(caseId);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            reloaded.Status);

        var resolvedRate = reloaded.Exceptions.Single(e => e.Id == rate.Id);
        Assert.True(resolvedRate.IsResolved);
        Assert.Equal(Reviewer,
            resolvedRate.ResolvedBy);
        Assert.Equal("Rate confirmed with the engagement manager at 950.",
            resolvedRate.Resolution);
        Assert.Equal(harness.Time.GetUtcNow(),
            resolvedRate.ResolvedAt);
    }

    [Fact]
    public async Task
        AcceptingAReview_MovesTheCaseToAwaitingApproval_AndRequestsTheDerivedApprovals()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());
        await harness.ConfirmInsuranceAsync(caseId);

        await harness.AcceptAsync(caseId);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            reloaded.Status);
        Assert.Null(reloaded.ContractorReference);
        Assert.Empty(await harness.OutboxMessagesForAsync(caseId));

        // The review is recorded as a review. Nobody has approved anything yet.
        var review = Assert.Single(reloaded.Decisions);
        Assert.Equal(DecisionType.Review,
            review.DecisionType);
        Assert.Equal(DecisionOutcome.Accepted,
            review.Outcome);

        var requestedAt = harness.Time.GetUtcNow();
        var engagement = Assert.Single(reloaded.Approvals,
            a => a.DecisionType == DecisionType.EngagementApproval);
        var finance = Assert.Single(reloaded.Approvals,
            a => a.DecisionType == DecisionType.FinanceApproval);
        Assert.Equal(2,
            reloaded.Approvals.Count);

        Assert.Equal("Priya Raman (engagement owner)",
            engagement.ApproverName);
        Assert.Equal("Lena Brandt (finance)",
            finance.ApproverName);

        Assert.All(reloaded.Approvals,
            approval =>
        {
            Assert.Equal(ApprovalStatus.Pending,
                approval.Status);
            Assert.Equal(reloaded.Version,
                approval.RequestedForVersion);
            Assert.Equal(requestedAt,
                approval.RequestedAt);
            Assert.Equal(requestedAt + harness.Approvals.ReminderAfter,
                approval.RemindAt);
            Assert.Equal(requestedAt + harness.Approvals.EscalateAfter,
                approval.EscalateAt);
            Assert.Equal(requestedAt + harness.Approvals.ExpireAfter,
                approval.ExpiresAt);
        });

        // Each persisted reference is the one the platform handed back for this
        // case and version.
        Assert.Equal(reloaded.Approvals.Select(a => a.ExternalReference).Order(),
            harness.ApprovalPlatform.Requests.Select(r => r.Reference).Order());
        Assert.All(harness.ApprovalPlatform.Requests,
            request =>
        {
            Assert.Equal(caseId,
                request.Request.CaseId);
            Assert.Equal(reloaded.Version,
                request.Request.CaseVersion);
        });
    }

    [Fact]
    public async Task
        ACleanCase_CannotBeAccepted_UntilAReviewerConfirmsTheInsurance()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());

        // The model read 2027-06-30 from the certificate. That is shown to the
        // reviewer, never trusted.
        var unconfirmed = Assert.Single((await harness.ReloadAsync(caseId)).Exceptions);
        Assert.Equal(InsuranceValidThroughEngagementRule.UnconfirmedRuleId,
            unconfirmed.RuleId);
        Assert.Equal(CaseExceptionSeverity.Blocking,
            unconfirmed.Severity);
        Assert.Equal(CallerRole.OperationsReviewer,
            unconfirmed.OwnerRole);
        Assert.Equal("2027-03-31",
            unconfirmed.SubmittedValue);
        Assert.Equal("2027-06-30",
            unconfirmed.FoundValue);
        Assert.Equal("insurance-certificate.txt, proposed by fake-analysis-model",
            unconfirmed.FoundIn);
        Assert.Contains("unconfirmed",
            unconfirmed.Description);

        var route = ExceptionRouting.RouteFor(InsuranceValidThroughEngagementRule.UnconfirmedRuleId);
        Assert.Equal(CallerRole.OperationsReviewer,
            route.Owner);
        Assert.True(route.Waivable);

        var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.AcceptAsync(caseId));
        Assert.Contains("INSURANCE-UNCONFIRMED",
            refusal.Message);
        Assert.Equal(OnboardingStatus.NeedsReview,
            (await harness.ReloadAsync(caseId)).Status);
        Assert.Empty(harness.ApprovalPlatform.Requests);

        // Confirming cover takes a recorded reason, like any other resolution.
        await Assert.ThrowsAsync<ArgumentException>(() => ResolveAsync(harness,
            caseId,
            unconfirmed.Id,
            "  "));
        await ResolveAsync(harness,
            caseId,
            unconfirmed.Id,
            "Certificate checked: covers through 2027-06-30.");
        await harness.AcceptAsync(caseId);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            reloaded.Status);

        var confirmed = reloaded.Exceptions.Single(e => e.Id == unconfirmed.Id);
        Assert.True(confirmed.IsResolved);
        Assert.Equal(Reviewer,
            confirmed.ResolvedBy);
        Assert.Equal("Certificate checked: covers through 2027-06-30.",
            confirmed.Resolution);
    }

    [Fact]
    public async Task
        Exceptions_CarryTheOwningRoleFromTheRoutingTable_AndBothConflictingValues()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());

        var reloaded = await harness.ReloadAsync(caseId);

        Assert.All(reloaded.Exceptions,
            e => Assert.Equal(ExceptionRouting.RouteFor(e.RuleId).Owner,
                e.OwnerRole));

        var rate = reloaded.Exceptions.Single(e => e.RuleId == "RATE-MAXIMUM");
        Assert.Equal(CallerRole.EngagementManager,
            rate.OwnerRole);
        Assert.Equal("850",
            rate.SubmittedValue);
        Assert.Equal("950",
            rate.FoundValue);
        Assert.Equal("statement-of-work.txt, proposed by fake-analysis-model",
            rate.FoundIn);

        var insurance = reloaded.Exceptions.Single(e => e.RuleId == "INSURANCE-COVERAGE");
        Assert.Equal(CallerRole.OperationsReviewer,
            insurance.OwnerRole);
        Assert.Equal("2027-03-31",
            insurance.SubmittedValue);
        Assert.Equal("2026-12-31",
            insurance.FoundValue);
        Assert.StartsWith("insurance-certificate.txt",
            insurance.FoundIn);
    }

    [Fact]
    public void EveryRuleAndEveryAttentionReason_HasAnOwnerInTheRoutingTable()
    {
        string[] ruleIds =
        [
            .. new OnboardingRuleEngine().RuleIds,
            // The insurance rule raises a second code when nobody has confirmed
            // cover yet.
            InsuranceValidThroughEngagementRule.UnconfirmedRuleId,
            OnboardingCase.AnalysisUnavailableRuleId,
            OnboardingCase.ContractorHandoffFailedRuleId,
            OnboardingCase.ApprovalExpiredRuleId
        ];

        Assert.All(ruleIds,
            ruleId => Assert.NotNull(ExceptionRouting.RouteFor(ruleId)));
        Assert.Equal(ruleIds.Order(),
            ExceptionRouting.Routes.Select(route => route.RuleId).Order());
        Assert.Throws<InvalidOperationException>(() => ExceptionRouting.RouteFor("NOT-A-RULE"));
    }

    [Fact]
    public async Task
        TheAlreadyRegisteredRule_RaisesABlockingException_ThatCannotBeWaived()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(
            TestRequests.AlreadyRegisteredSubcontractorRequest(),
            CannedAnalyses.ForCleanCase());

        var registered = Assert.Single((await harness.ReloadAsync(caseId)).Exceptions,
            e => e.RuleId == "ALREADY-REGISTERED");
        Assert.Equal(CaseExceptionSeverity.Blocking,
            registered.Severity);
        Assert.Equal(CallerRole.FinanceApprover,
            registered.OwnerRole);
        Assert.Contains("CTR-0412",
            registered.FoundValue);
        Assert.Equal("the contractor registry",
            registered.FoundIn);
        Assert.Contains("Rasmus Tolvanen",
            registered.SubmittedValue);

        // Accepting would register Rasmus a second time, so neither a reason
        // nor acceptance gets past it,
        // even once the insurance is confirmed.
        await harness.ConfirmInsuranceAsync(caseId);
        await Assert.ThrowsAsync<DecisionRefusedException>(() =>
            ResolveAsync(harness,
                caseId,
                registered.Id,
                "He is a different Rasmus."));
        var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.AcceptAsync(caseId));
        Assert.Contains("ALREADY-REGISTERED",
            refusal.Message);
        Assert.DoesNotContain("INSURANCE-UNCONFIRMED",
            refusal.Message);

        Assert.Equal(OnboardingStatus.NeedsReview,
            (await harness.ReloadAsync(caseId)).Status);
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
}
