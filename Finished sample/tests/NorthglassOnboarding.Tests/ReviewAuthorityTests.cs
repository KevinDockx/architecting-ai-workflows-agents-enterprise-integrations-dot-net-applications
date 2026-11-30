using System.Reflection;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Recovery;
using NorthglassOnboarding.Application.Rules;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// Review decisions take their authority from the caller the host identified,
/// never from the
/// request, and they are checked against <see cref="ReviewPolicy"/>. A refused
/// decision is
/// recorded on the case the same way a refused capability call is.
/// </summary>
public class ReviewAuthorityTests
{
    private const string Confirmation =
        "Certificate checked: covers through 2027-06-30.";

    private static readonly string[] IdentityParameterNames =
        ["reviewer", "reviewedBy", "actor", "actAs", "caller", "decidedBy",
            "role"];

    public static TheoryData<string, CallerRole> NonReviewerAttempts => new()
    {
        { ReviewPolicy.BeginReview, CallerRole.EngagementManager },
        { ReviewPolicy.BeginReview, CallerRole.FinanceApprover },
        { ReviewPolicy.ResolveException, CallerRole.EngagementManager },
        { ReviewPolicy.ResolveException, CallerRole.FinanceApprover },
        { ReviewPolicy.AcceptReview, CallerRole.EngagementManager },
        { ReviewPolicy.AcceptReview, CallerRole.FinanceApprover },
        { ReviewPolicy.RejectReview, CallerRole.EngagementManager },
        { ReviewPolicy.RejectReview, CallerRole.FinanceApprover },
        { ReviewPolicy.RunAnalysis, CallerRole.EngagementManager },
        { ReviewPolicy.RunAnalysis, CallerRole.FinanceApprover }
    };

    [Fact]
    public void
        TheReviewRecoveryAndCoordinatorServices_OfferNoWayToSayWhoIsActing()
    {
        var methods = new[] { typeof(OnboardingCaseService),
            typeof(CaseRecoveryService), typeof(CasePreparationService) }
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags
                    .DeclaredOnly));

        Assert.All(methods.SelectMany(method => method.GetParameters()),
            parameter =>
        {
            Assert.NotEqual(typeof(Caller),
                parameter.ParameterType);
            Assert.NotEqual(typeof(CallerRole),
                parameter.ParameterType);
            Assert.DoesNotContain(parameter.Name,
                IdentityParameterNames,
                StringComparer.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task
        ReviewDecisions_AndResolutions_RecordTheCallerFromTheCallerContext()
    {
        // Not one of the known demo people, so the name can only have come from
        // the context.
        var reviewer = new Caller("Sam Ortega (operations)",
            CallerRole.OperationsReviewer);

        await using var harness = await OnboardingTestHarness.CreateAsync();
        Guid caseId;
        await using (var context = harness.CreateContext())
        {
            var service = harness.CreateService(context,
                reviewer);
            caseId = (await service.SubmitAsync(TestRequests.ThreeDocumentRequest())).Id;
            await service.BeginReviewAsync(caseId);
        }

        var unconfirmed = Assert.Single((await harness.ReloadAsync(caseId)).Exceptions);
        await using (var context = harness.CreateContext())
        {
            var service = harness.CreateService(context,
                reviewer);
            await service.ResolveExceptionAsync(caseId,
                unconfirmed.Id,
                Confirmation);
            await service.RejectAsync(caseId,
                "The engagement was cancelled.");
        }

        var reloaded = await harness.ReloadAsync(caseId);

        Assert.Equal(OnboardingStatus.Rejected,
            reloaded.Status);
        Assert.Equal(reviewer.Name,
            Assert.Single(reloaded.Exceptions).ResolvedBy);
        Assert.Equal(2,
            reloaded.Decisions.Count);
        Assert.All(reloaded.Decisions,
            decision => Assert.Equal(reviewer.Name,
                decision.DecidedBy));
        Assert.Empty(reloaded.CapabilityAttempts);
    }

    [Theory]
    [MemberData(
        nameof(NonReviewerAttempts)
    )]
    public async Task
        EachReviewAction_IsRefusedForOtherRoles_AndTheRefusalIsRecorded(string action,
            CallerRole role)
    {
        var caller = role == CallerRole.EngagementManager ? TestCallerContext
            .EngagementManager : TestCallerContext.FinanceApprover;

        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = action == ReviewPolicy.BeginReview
            ? await SubmitAsync(harness)
            : await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);

        var expectedReason = $"The {CallerRoleNames.Display(role)} role may not take the review action " +
            $"{action}.";

        await using (var context = harness.CreateContext())
        {
            var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => TakeAsync(
                harness.CreateService(context,
                    caller),
                action,
                before));
            Assert.Equal(expectedReason,
                refusal.Message);
        }

        var after = await harness.ReloadAsync(caseId);

        // Nothing was decided...
        Assert.Equal(before.Status,
            after.Status);
        Assert.Equal(before.Version,
            after.Version);
        Assert.Equal(before.Decisions.Count,
            after.Decisions.Count);
        Assert.Equal(before.Exceptions.Count(e => e.IsResolved),
            after.Exceptions.Count(e => e.IsResolved));
        Assert.Empty(after.Approvals);

        // ...but the attempt is evidence: who, in which role, when, what, and
        // why not.
        var recorded = Assert.Single(after.CapabilityAttempts,
            attempt => attempt.Capability == action);
        Assert.Equal(CapabilityOutcome.Rejected,
            recorded.Outcome);
        Assert.Equal(caller.Name,
            recorded.CallerName);
        Assert.Equal(role,
            recorded.CallerRole);
        Assert.Equal(ReviewPolicy.RuleFor(action)!.Effect,
            recorded.Effect);
        Assert.Equal(harness.Time.GetUtcNow(),
            recorded.AttemptedAt);
        Assert.Equal(expectedReason,
            recorded.Detail);
    }

    [Fact]
    public async Task
        AcceptingWithAnUnresolvedBlockingException_IsRefusedAndRecorded()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());

        string message;
        await using (var context = harness.CreateContext())
        {
            var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness
                .CreateService(context).AcceptAsync(
                caseId,
                "Looks fine."));
            message = refusal.Message;
        }

        Assert.Contains(InsuranceValidThroughEngagementRule.UnconfirmedRuleId,
            message);

        var reloaded = await harness.ReloadAsync(caseId);

        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);
        Assert.Empty(reloaded.Approvals);
        Assert.Empty(harness.ApprovalPlatform.Requests);
        Assert.DoesNotContain(reloaded.Decisions,
            decision => decision.Outcome == DecisionOutcome.Accepted);

        var recorded = Assert.Single(reloaded.CapabilityAttempts);
        Assert.Equal(ReviewPolicy.AcceptReview,
            recorded.Capability);
        Assert.Equal(CapabilityOutcome.Rejected,
            recorded.Outcome);
        Assert.Equal(TestCallerContext.OperationsReviewer.Name,
            recorded.CallerName);
        Assert.Equal(CallerRole.OperationsReviewer,
            recorded.CallerRole);
        Assert.Equal(harness.Time.GetUtcNow(),
            recorded.AttemptedAt);
        Assert.Equal(message,
            recorded.Detail);
    }

    [Fact]
    public async Task
        ResolvingWithoutAReason_IsAValidationError_AndIsNotRecorded()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());
        var unconfirmed = Assert.Single((await harness.ReloadAsync(caseId)).Exceptions);

        await using (var context = harness.CreateContext())
        {
            await Assert.ThrowsAsync<ArgumentException>(() => harness.CreateService(context,
                TestCallerContext.EngagementManager).ResolveExceptionAsync(caseId,
                    unconfirmed.Id,
                    "  "));
        }

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.False(Assert.Single(reloaded.Exceptions).IsResolved);
        Assert.Empty(reloaded.CapabilityAttempts);
    }

    [Fact]
    public async Task
        AReviewAction_WithNoIdentifiedCaller_IsRefusedAndRecorded()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await SubmitAsync(harness);

        await using (var context = harness.CreateContext())
        {
            var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.CreateService(
                context,
                caller: null).BeginReviewAsync(caseId));
            Assert.Equal("No caller was identified, so BeginReview was refused.",
                refusal.Message);
        }

        var reloaded = await harness.ReloadAsync(caseId);

        Assert.Equal(OnboardingStatus.Submitted,
            reloaded.Status);
        Assert.Empty(reloaded.Exceptions);
        var recorded = Assert.Single(reloaded.CapabilityAttempts);
        Assert.Equal(ReviewPolicy.BeginReview,
            recorded.Capability);
        Assert.Equal("unidentified caller",
            recorded.CallerName);
        Assert.Null(recorded.CallerRole);
    }

    [Fact]
    public async Task
        AReviewAction_OnACaseInTheWrongStatus_IsRefusedAndRecorded()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await SubmitAsync(harness);

        await using (var context = harness.CreateContext())
        {
            var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness
                .CreateService(context).AcceptAsync(
                caseId,
                "Looks fine."));
            Assert.Equal((
                    "AcceptReview is not allowed while case "
                    + "ONB-2026-0001 is Submitted."
                ),
                refusal.Message);
        }

        var reloaded = await harness.ReloadAsync(caseId);

        Assert.Equal(OnboardingStatus.Submitted,
            reloaded.Status);
        Assert.Empty(reloaded.Decisions);
        var recorded = Assert.Single(reloaded.CapabilityAttempts);
        Assert.Equal(ReviewPolicy.AcceptReview,
            recorded.Capability);
        Assert.Equal(TestCallerContext.OperationsReviewer.Name,
            recorded.CallerName);
        Assert.Equal(CallerRole.OperationsReviewer,
            recorded.CallerRole);
    }

    [Fact]
    public async Task
        RunAnalysis_WithNoIdentifiedCaller_IsRefusedAndRecorded_AndKeepsTheCaseAsItWas()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());
        var before = await harness.ReloadAsync(caseId);

        await using (var context = harness.CreateContext())
        {
            var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.CreateService(
                context,
                caller: null).QueueForAnalysisAsync(caseId));
            Assert.Equal("No caller was identified, so RunAnalysis was refused.",
                refusal.Message);
        }

        var after = await harness.ReloadAsync(caseId);

        // A re-run would discard the proposals and exceptions. A refused one
        // leaves them alone.
        Assert.Equal(OnboardingStatus.NeedsReview,
            after.Status);
        Assert.Equal(before.Version,
            after.Version);
        Assert.Equal(before.CandidateFacts.Count,
            after.CandidateFacts.Count);
        Assert.Equal(before.Exceptions.Count,
            after.Exceptions.Count);

        var recorded = Assert.Single(after.CapabilityAttempts);
        Assert.Equal(ReviewPolicy.RunAnalysis,
            recorded.Capability);
        Assert.Equal(CapabilityOutcome.Rejected,
            recorded.Outcome);
        Assert.Equal(ReviewPolicy.RuleFor(ReviewPolicy.RunAnalysis)!.Effect,
            recorded.Effect);
        Assert.Equal("unidentified caller",
            recorded.CallerName);
        Assert.Null(recorded.CallerRole);
    }

    [Fact]
    public async Task RunAnalysis_ByAnAgent_IsRefusedAndRecorded()
    {
        var agent = CasePreparationPolicy.CoordinatorActingFor(TestCallerContext.OperationsReviewer.Name);

        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());

        await using (var context = harness.CreateContext())
        {
            var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.CreateService(
                context,
                agent).QueueForAnalysisAsync(caseId));
            Assert.Equal(
                $"The {CallerRoleNames.Display(CallerRole.CasePreparationAgent)} role may not take the " +
                    $"review action RunAnalysis.",
                refusal.Message);
        }

        var after = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            after.Status);
        var recorded = Assert.Single(after.CapabilityAttempts);
        Assert.Equal(ReviewPolicy.RunAnalysis,
            recorded.Capability);
        Assert.Equal(agent.Name,
            recorded.CallerName);
        Assert.Equal(CallerRole.CasePreparationAgent,
            recorded.CallerRole);
    }

    [Fact]
    public async Task
        RunAnalysis_ByTheOperationsReviewer_StartsAFreshAssessment_ResolutionsIncluded()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest(),
            CannedAnalyses.ForCleanCase());
        await harness.ConfirmInsuranceAsync(caseId);
        var before = await harness.ReloadAsync(caseId);

        await using (var context = harness.CreateContext())
        {
            await harness.CreateService(context,
                TestCallerContext.OperationsReviewer).QueueForAnalysisAsync(caseId);
        }

        var after = await harness.ReloadAsync(caseId);

        Assert.Equal(OnboardingStatus.Analyzing,
            after.Status);
        Assert.Equal(before.Version + 1,
            after.Version);
        Assert.Empty(after.CandidateFacts);

        // The confirmed insurance goes too: the next analysis is reviewed from
        // the start.
        Assert.Contains(before.Exceptions,
            caseException => caseException.IsResolved);
        Assert.Empty(after.Exceptions);
        Assert.Empty(after.CapabilityAttempts);
    }

    [Fact]
    public async Task
        RunAnalysis_OnACaseAlreadyBeingAnalysed_IsRefusedAndRecorded()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();

        Guid caseId;
        await using (var context = harness.CreateContext())
        {
            caseId = (await harness.CreateService(context,
                TestCallerContext.EngagementManager)
                .SubmitForAnalysisAsync(TestRequests.ThreeDocumentRequest())).Id;
        }

        var before = await harness.ReloadAsync(caseId);

        await using (var context = harness.CreateContext())
        {
            var refusal = await Assert.ThrowsAsync<DecisionRefusedException>(() => harness
                .CreateService(context).QueueForAnalysisAsync(caseId));
            Assert.Equal((
                    "RunAnalysis is not allowed while case ONB-2026-0001 "
                    + "is Analyzing."
                ),
                refusal.Message);
        }

        var after = await harness.ReloadAsync(caseId);

        Assert.Equal(before.Version,
            after.Version);
        var recorded = Assert.Single(after.CapabilityAttempts);
        Assert.Equal(ReviewPolicy.RunAnalysis,
            recorded.Capability);
        Assert.Equal(CapabilityOutcome.Rejected,
            recorded.Outcome);
        Assert.Equal(TestCallerContext.OperationsReviewer.Name,
            recorded.CallerName);
    }

    private static async Task<Guid> SubmitAsync(OnboardingTestHarness harness)
    {
        await using var context = harness.CreateContext();
        return (await harness.CreateService(context).SubmitAsync(TestRequests.ThreeDocumentRequest())).Id;
    }

    private static Task TakeAsync(OnboardingCaseService service,
        string action,
        OnboardingCase onboardingCase) => action switch
    {
        ReviewPolicy.BeginReview => service.BeginReviewAsync(onboardingCase.Id),
        ReviewPolicy.ResolveException => service.ResolveExceptionAsync(onboardingCase.Id,
            onboardingCase.Exceptions.First(caseException => !caseException.IsResolved).Id,
            Confirmation),
        ReviewPolicy.AcceptReview => service.AcceptAsync(onboardingCase.Id,
            "Looks fine to me."),
        ReviewPolicy.RejectReview => service.RejectAsync(onboardingCase.Id,
            "Not needed after all."),
        ReviewPolicy.RunAnalysis => service.QueueForAnalysisAsync(onboardingCase.Id),
        _ => throw new ArgumentOutOfRangeException(nameof(action),
            action,
            "Not a review action.")
    };
}
