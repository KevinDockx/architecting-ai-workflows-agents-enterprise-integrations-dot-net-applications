using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

/// <summary>An approval result applies only to the case, request and version it
/// was requested for.</summary>
public class ApprovalCorrelationTests
{
    [Theory]
    [InlineData(
        850,
        800,
        true
    )]
    [InlineData(
        800,
        800,
        false
    )]
    [InlineData(
        700,
        800,
        false
    )]
    [InlineData(
        850,
        900,
        false
    )]
    public void
        FinanceApproval_IsRequiredAboveTheConfiguredThreshold_AndNotBelowIt(decimal rate,
            decimal threshold,
            bool financeRequired)
    {
        var onboardingCase = OnboardingCase.Submit("ONB-2026-0001",
            TestRequests.ThreeDocumentRequest(rate),
            TestCallerContext.EngagementManager.Name,
            new DateTimeOffset(2026,
                10,
                2,
                9,
                0,
                0,
                TimeSpan.Zero));

        var required = ApprovalRequester.RequiredFor(onboardingCase,
            new ApprovalOptions { FinanceRateThreshold = threshold });

        DecisionType[] expected = financeRequired
            ? [DecisionType.EngagementApproval, DecisionType.FinanceApproval]
            : [DecisionType.EngagementApproval];
        Assert.Equal(expected,
            required);
    }

    [Fact]
    public void
        TheDefaults_AreBusinessTimings_AndRequireFinanceForBothSampleSets()
    {
        var options = new ApprovalOptions().Validate();

        Assert.Equal(800m,
            options.FinanceRateThreshold);
        Assert.Equal(TimeSpan.FromDays(1),
            options.ReminderAfter);
        Assert.Equal(TimeSpan.FromDays(2),
            options.EscalateAfter);
        Assert.Equal(TimeSpan.FromDays(5),
            options.ExpireAfter);
        Assert.Throws<InvalidOperationException>(() =>
            new ApprovalOptions { EscalateAfter = TimeSpan.FromHours(1) }.Validate());
    }

    [Fact]
    public async Task
        TheRequester_CannotApproveTheirOwnCase_WhenTheCallbackComesFromThem()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var engagement = await ApprovalAsync(harness,
            caseId,
            DecisionType.EngagementApproval);

        var result = await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            "Marek Hollands (engagement manager)");

        Assert.Equal(ApprovalCallbackOutcome.Refused,
            result.Outcome);
        Assert.Contains("may not approve",
            result.Detail);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            reloaded.Status);
        Assert.Equal(ApprovalStatus.Pending,
            reloaded.Approvals.Single(a => a.Id == engagement.Id).Status);
        Assert.Equal(ApprovalCallbackOutcome.Refused,
            Assert.Single(reloaded.ApprovalCallbacks).Outcome);
    }

    [Fact]
    public async Task TheRequester_CannotBeAskedToApproveTheirOwnCase()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var engagementOwner = new Caller("Priya Raman (engagement manager)",
            CallerRole.EngagementManager);

        Guid caseId;
        await using (var context = harness.CreateContext())
        {
            caseId = (await harness.CreateService(context,
                engagementOwner).SubmitAsync(TestRequests.ThreeDocumentRequest())).Id;
            await harness.CreateService(context).BeginReviewAsync(caseId);
        }

        // Priya owns ENG-4471, so the engagement approval would go to the
        // person who requested the case.
        // Starting the review ran the rules, and segregation of duties already
        // blocks the accept.
        var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.AcceptAsync(caseId));
        Assert.Contains("SEGREGATION-OF-DUTIES",
            refusal.Message);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);
        Assert.Empty(reloaded.Approvals);
        Assert.Empty(harness.ApprovalPlatform.Requests);

        // Behind the rule, the approval requester refuses on its own before the
        // platform is asked.
        await using (var context = harness.CreateContext())
        {
            var onboardingCase = await harness.CreateService(context).FindCaseAsync(caseId);
            var direct = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness
                .CreateApprovalRequester(context).RequestAsync(
                onboardingCase!,
                harness.Time.GetUtcNow()));
            Assert.Contains("may not approve their own case",
                direct.Message);
        }

        Assert.Empty(harness.ApprovalPlatform.Requests);
    }

    [Fact]
    public async Task AValidCallback_IsApplied_ToTheRequestItBelongsTo()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var version = (await harness.ReloadAsync(caseId)).Version;
        var engagement = await ApprovalAsync(harness,
            caseId,
            DecisionType.EngagementApproval);

        var result = await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            engagement.ApproverName);

        Assert.Equal(ApprovalCallbackOutcome.Applied,
            result.Outcome);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(ApprovalStatus.Approved,
            reloaded.Approvals.Single(a => a.Id == engagement.Id).Status);
        var decision = Assert.Single(reloaded.Decisions,
            d => d.DecisionType == DecisionType.EngagementApproval);
        Assert.Equal(DecisionOutcome.Accepted,
            decision.Outcome);
        Assert.Equal(engagement.ApproverName,
            decision.DecidedBy);

        // Still waiting for finance, and an applied approval is not a state
        // change on its own.
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            reloaded.Status);
        Assert.Equal(version,
            reloaded.Version);
    }

    [Fact]
    public async Task ADuplicateCallback_IsIgnored_AndRecorded()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var engagement = await ApprovalAsync(harness,
            caseId,
            DecisionType.EngagementApproval);

        await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            engagement.ApproverName);
        var repeat = await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            engagement.ApproverName);

        Assert.Equal(ApprovalCallbackOutcome.Duplicate,
            repeat.Outcome);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Single(reloaded.Decisions,
            d => d.DecisionType == DecisionType.EngagementApproval);
        Assert.Equal([ApprovalCallbackOutcome.Applied, ApprovalCallbackOutcome
                .Duplicate],
            reloaded.ApprovalCallbacks.OrderBy(c => c.ReceivedAt).ThenBy(c => c.Outcome).Select(c => c
                .Outcome));
        Assert.Contains("already approved",
            reloaded.ApprovalCallbacks.Single(c => c.Outcome == ApprovalCallbackOutcome.Duplicate).Detail);
    }

    [Fact]
    public async Task
        ACallbackForACaseThatMovedOn_IsRejectedAsStale_AndRecordedWithTheReason()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var engagement = await ApprovalAsync(harness,
            caseId,
            DecisionType.EngagementApproval);
        var finance = await ApprovalAsync(harness,
            caseId,
            DecisionType.FinanceApproval);

        // Finance rejects first, so the case moves on while the engagement
        // approval is still out.
        await harness.CallbackAsync(caseId,
            finance.ExternalReference,
            ApprovalOutcome.Rejected,
            finance.ApproverName);
        var late = await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            engagement.ApproverName);

        Assert.Equal(ApprovalCallbackOutcome.Stale,
            late.Outcome);
        Assert.Contains($"requested for version {engagement.RequestedForVersion}",
            late.Detail);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Rejected,
            reloaded.Status);
        Assert.Equal(ApprovalStatus.Superseded,
            reloaded.Approvals.Single(a => a.Id == engagement.Id).Status);
        Assert.DoesNotContain(reloaded.Decisions,
            d => d.DecisionType == DecisionType.EngagementApproval);
        Assert.Equal(ApprovalCallbackOutcome.Stale,
            reloaded.ApprovalCallbacks.Single(c => c.ExternalReference == engagement.ExternalReference)
                .Outcome);
    }

    [Fact]
    public async Task AnUnknownReference_IsRefused_AndRecordedOnTheCaseItNamed()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);

        var result = await harness.CallbackAsync(caseId,
            "APR-9999",
            ApprovalOutcome.Approved,
            "Priya Raman");
        var nowhere = await harness.CallbackAsync(Guid.NewGuid(),
            "APR-9998",
            ApprovalOutcome.Approved,
            "Priya Raman");

        Assert.Equal(ApprovalCallbackOutcome.Refused,
            result.Outcome);
        Assert.Contains("no approval request with reference APR-9999",
            result.Detail);
        Assert.Equal(ApprovalCallbackOutcome.Refused,
            nowhere.Outcome);
        Assert.Null(nowhere.CaseId);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(before.Status,
            reloaded.Status);
        Assert.Equal(before.Version,
            reloaded.Version);
        Assert.All(reloaded.Approvals,
            a => Assert.Equal(ApprovalStatus.Pending,
                a.Status));
        Assert.Equal("APR-9999",
            Assert.Single(reloaded.ApprovalCallbacks).ExternalReference);
    }

    [Fact]
    public async Task AReferenceThatBelongsToAnotherCase_IsRefused()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var first = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var second = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var engagement = await ApprovalAsync(harness,
            first,
            DecisionType.EngagementApproval);

        var result = await harness.CallbackAsync(second,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            engagement.ApproverName);

        Assert.Equal(ApprovalCallbackOutcome.Refused,
            result.Outcome);
        Assert.Equal(ApprovalStatus.Pending,
            (await harness.ReloadAsync(first)).Approvals.Single(a => a.Id == engagement.Id).Status);
        Assert.Empty((await harness.ReloadAsync(second)).ApprovalCallbacks);
    }

    [Fact]
    public async Task ARejection_MovesTheCaseToRejected_AndPublishesNothing()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var finance = await ApprovalAsync(harness,
            caseId,
            DecisionType.FinanceApproval);

        var result = await harness.CallbackAsync(caseId,
            finance.ExternalReference,
            ApprovalOutcome.Rejected,
            finance.ApproverName);

        Assert.Equal(ApprovalCallbackOutcome.Applied,
            result.Outcome);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Rejected,
            reloaded.Status);

        // The callback records the version it arrived at, not the one its own
        // decision produced.
        Assert.Equal(finance.RequestedForVersion,
            Assert.Single(reloaded.ApprovalCallbacks).CaseVersion);
        Assert.Equal(finance.RequestedForVersion + 1,
            reloaded.Version);
        var decision = Assert.Single(reloaded.Decisions,
            d => d.DecisionType == DecisionType.FinanceApproval);
        Assert.Equal(DecisionOutcome.Rejected,
            decision.Outcome);
        Assert.Equal(ApprovalStatus.Superseded,
            reloaded.Approvals.Single(a => a.DecisionType == DecisionType.EngagementApproval).Status);
        Assert.Empty(await harness.OutboxMessagesForAsync(caseId));
    }

    private static async Task<CaseApproval> ApprovalAsync(OnboardingTestHarness harness,
        Guid caseId,
        DecisionType decisionType) =>
        (await harness.ReloadAsync(caseId)).CurrentApprovals.Single(a => a.DecisionType == decisionType);
}
