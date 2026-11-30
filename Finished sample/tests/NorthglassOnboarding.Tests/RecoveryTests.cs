using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;
using NorthglassOnboarding.Application.Recovery;
using NorthglassOnboarding.Infrastructure.Contractors;

namespace NorthglassOnboarding.Tests;

/// <summary>NeedsAttention has explicit, authorized, recorded ways
/// forward.</summary>
public class RecoveryTests
{
    private const string Reason =
        "Foundry is down for maintenance today; reviewing by hand.";

    [Fact]
    public async Task
        ReviewManually_MovesAnAnalysisUnavailableCase_ToNeedsReview_WithoutTheModel()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseWithAnalysisUnavailableAsync(TestRequests
            .ThreeDocumentRequest());

        var result = await RecoverAsync(harness,
            TestCallerContext.OperationsReviewer,
            s => s.ReviewManuallyAsync(caseId,
                Reason));

        Assert.Equal(RecoveryOutcome.Completed,
            result.Outcome);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsReview,
            reloaded.Status);
        Assert.Null(reloaded.AttentionReason);
        Assert.Empty(reloaded.CandidateFacts);

        var unavailable = reloaded.Exceptions.Single(e => e.RuleId == OnboardingCase
            .AnalysisUnavailableRuleId);
        Assert.True(unavailable.IsResolved);
        Assert.Equal(TestCallerContext.OperationsReviewer.Name,
            unavailable.ResolvedBy);
        Assert.Equal(Reason,
            unavailable.Resolution);

        // The deterministic rules still ran: with nothing extracted, nobody has
        // confirmed the insurance.
        var unconfirmed = Assert.Single(reloaded.Exceptions,
            e => e.RuleId == "INSURANCE-UNCONFIRMED");
        Assert.Equal(CaseExceptionSeverity.Blocking,
            unconfirmed.Severity);

        var action = Assert.Single(reloaded.RecoveryActions);
        Assert.Equal(RecoveryActionType.ReviewManually,
            action.Action);
        Assert.Equal(AttentionReason.AnalysisUnavailable,
            action.AttentionReason);
        Assert.Equal(TestCallerContext.OperationsReviewer.Name,
            action.ActorName);
        Assert.Equal(CallerRole.OperationsReviewer,
            action.ActorRole);
        Assert.Equal(Reason,
            action.Reason);
        Assert.Equal(RecoveryOutcome.Completed,
            action.Outcome);
        Assert.Equal(harness.Time.GetUtcNow(),
            action.RecordedAt);

        // A model-free path all the way to approval, once the reviewer has
        // checked the certificate.
        await Assert.ThrowsAsync<DecisionRefusedException>(() => harness.AcceptAsync(caseId));
        await harness.ConfirmInsuranceAsync(caseId);
        await harness.AcceptAsync(caseId);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            (await harness.ReloadAsync(caseId)).Status);
    }

    [Fact]
    public async Task
        RetryHandoff_ReconcilesByTheOriginalKey_AndDoesNotCreateASecondContractor()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var registry = new LocalContractorRegistry();
        var (caseId, originalKey) = await CreateCaseWithFailedHandoffAsync(harness,
            registry);

        // The registry did create the contractor under the original key, after
        // the handler gave up.
        registry.Configure(ContractorRegistryMode.Normal,
            TimeSpan.Zero);
        var created = await registry.CreateContractorAsync(new NewContractor("Ida Fernqvist",
            "Fernqvist Software AB",
            "ida@fernqvist.example"),
            originalKey,
            caseId);

        var result = await RecoverAsync(harness,
            TestCallerContext.OperationsReviewer,
            s => s.RetryHandoffAsync(caseId,
                "Finance says the registry is back."),
            registry);

        Assert.Equal(RecoveryOutcome.Completed,
            result.Outcome);
        Assert.Contains(originalKey,
            result.Detail);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Completed,
            reloaded.Status);
        Assert.Equal(created.ContractorId,
            reloaded.ContractorReference);
        Assert.Single(registry.CreatedContractors);
        Assert.Single(await harness.OutboxMessagesForAsync(caseId));
        Assert.Equal(HandoffOutcome.Reconciled,
            reloaded.HandoffAttempts.MaxBy(a => a.Attempt)!.Outcome);
    }

    [Fact]
    public async Task RetryHandoff_RequeuesWithTheOriginalKey_NeverANewOne()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var registry = new LocalContractorRegistry();
        var (caseId, originalKey) = await CreateCaseWithFailedHandoffAsync(harness,
            registry);
        registry.Configure(ContractorRegistryMode.Normal,
            TimeSpan.Zero);

        await RecoverAsync(harness,
            TestCallerContext.OperationsReviewer,
            s => s.RetryHandoffAsync(caseId,
                "Finance says the registry is back."),
            registry);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.Provisioning,
            reloaded.Status);

        // The failed message itself goes back in the queue, so there is still
        // one message for the key.
        var retry = Assert.Single(await harness.OutboxMessagesForAsync(caseId));
        Assert.Equal(OutboxMessageState.Pending,
            retry.State);
        Assert.Equal(0,
            retry.Attempts);
        Assert.Equal(originalKey,
            retry.IdempotencyKey);
        Assert.Equal(originalKey,
            retry.ReadPayload<CreateContractorMessage>().IdempotencyKey);

        // The case version moved on, but the key did not.
        Assert.NotEqual($"{caseId}:v{reloaded.Version}",
            originalKey);

        await using (var context = harness.CreateContext())
        {
            await harness.CreateDispatcher(context,
                registry).DispatchAsync(retry.Id);
        }

        var contractor = Assert.Single(registry.CreatedContractors);
        Assert.Equal(originalKey,
            contractor.IdempotencyKey);
        Assert.Equal(OnboardingStatus.Completed,
            (await harness.ReloadAsync(caseId)).Status);
    }

    [Fact]
    public async Task
        RequestApprovalAgain_AsksAtTheCurrentVersion_SoAnswersToTheExpiredRequestsAreStale()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var expired = (await harness.ReloadAsync(caseId)).CurrentApprovals.Single(a => a
            .DecisionType == DecisionType.FinanceApproval);

        harness.Time.Advance(harness.Approvals.ExpireAfter);
        await using (var context = harness.CreateContext())
        {
            await harness.CreateDeadlineService(context).CheckAsync();
        }

        await RecoverAsync(harness,
            TestCallerContext.OperationsReviewer,
            s => s.RequestApprovalAgainAsync(caseId,
                "Lena is back from leave; asking again."));

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            reloaded.Status);
        Assert.Equal(2,
            reloaded.CurrentApprovals.Count);
        Assert.All(reloaded.CurrentApprovals,
            a => Assert.Equal(ApprovalStatus.Pending,
                a.Status));
        Assert.Equal(4,
            reloaded.Approvals.Count);
        Assert.True(reloaded.Exceptions.Single(e => e.RuleId == OnboardingCase.ApprovalExpiredRuleId)
            .IsResolved);

        var late = await harness.CallbackAsync(caseId,
            expired.ExternalReference,
            ApprovalOutcome.Approved,
            expired.ApproverName);
        Assert.Equal(ApprovalCallbackOutcome.Stale,
            late.Outcome);
    }

    [Fact]
    public async Task
        RecoveryActions_RequireAReason_AndAreRefusedForOtherRoles()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseWithAnalysisUnavailableAsync(TestRequests
            .ThreeDocumentRequest());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            RecoverAsync(harness,
                TestCallerContext.OperationsReviewer,
                s => s.ReviewManuallyAsync(caseId,
                    "  ")));
        Assert.Empty((await harness.ReloadAsync(caseId)).RecoveryActions);

        var manager = await RecoverAsync(harness,
            TestCallerContext.EngagementManager,
            s => s.ReviewManuallyAsync(caseId,
                Reason));
        var finance = await RecoverAsync(harness,
            TestCallerContext.FinanceApprover,
            s => s.RejectAsync(caseId,
                "Not worth the trouble."));
        var nobody = await RecoverAsync(harness,
            caller: null,
            s => s.ReviewManuallyAsync(caseId,
                Reason));
        var wrongCategory = await RecoverAsync(harness,
            TestCallerContext.OperationsReviewer,
            s => s.RetryHandoffAsync(caseId,
                Reason));

        Assert.All([manager, finance, nobody, wrongCategory],
            result => Assert.Equal(RecoveryOutcome.Refused,
                result.Outcome));
        Assert.Contains("engagement manager role may not",
            manager.Detail);
        Assert.Contains("recovers from HandoffFailed",
            wrongCategory.Detail);

        var reloaded = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsAttention,
            reloaded.Status);
        Assert.Equal(AttentionReason.AnalysisUnavailable,
            reloaded.AttentionReason);
        Assert.Equal(4,
            reloaded.RecoveryActions.Count);
        Assert.All(reloaded.RecoveryActions,
            action => Assert.Equal(RecoveryOutcome.Refused,
                action.Outcome));
        Assert.Contains(reloaded.RecoveryActions,
            action =>
            action.ActorName == TestCallerContext.EngagementManager.Name
                && action.ActorRole == CallerRole.EngagementManager);
    }

    private static async Task<RecoveryResult> RecoverAsync(OnboardingTestHarness harness,
        Caller? caller,
        Func<CaseRecoveryService, Task<RecoveryResult>> action,
        IContractorRegistry? registry = null)
    {
        await using var context = harness.CreateContext();
        return await action(harness.CreateRecoveryService(context,
            caller,
            registry));
    }

    /// <summary>Drives a provisioning case through every retry against an
    /// unavailable registry.</summary>
    private static async Task<(Guid CaseId, string OriginalKey)>
        CreateCaseWithFailedHandoffAsync(OnboardingTestHarness harness,
            LocalContractorRegistry registry)
    {
        registry.Configure(ContractorRegistryMode.Unavailable,
            TimeSpan.Zero);
        var caseId = await harness.CreateCaseInProvisioningAsync(TestRequests.ThreeDocumentRequest());
        var message = Assert.Single(await harness.OutboxMessagesForAsync(caseId));
        var policy = OutboxRetryPolicy.Default;

        for (var attempt = 1; attempt <= policy.MaxAttempts; attempt++)
        {
            await using var context = harness.CreateContext();
            await harness.CreateDispatcher(context,
                registry).DispatchAsync(message.Id);
            harness.Time.Advance(policy.DelayAfter(attempt));
        }

        var failed = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsAttention,
            failed.Status);
        Assert.Equal(AttentionReason.HandoffFailed,
            failed.AttentionReason);

        return (caseId, message.ReadPayload<CreateContractorMessage>()
            .IdempotencyKey);
    }
}
