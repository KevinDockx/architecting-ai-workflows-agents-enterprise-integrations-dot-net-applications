using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// The case-preparation agent role holds exactly what preparing a package
/// needs. These checks
/// run against the policies and services directly, with no model at all,
/// because the boundary
/// must not depend on what a model is told.
/// </summary>
public sealed class CasePreparationAgentRoleTests
{
    private static readonly Caller Agent = CasePreparationPolicy
        .CoordinatorActingFor(OnboardingTestHarness.Reviewer);

    [Fact]
    public async Task
        TheAgentRole_HoldsOnlyReadProposeAndRequest_AndCannotApprove()
    {
        Assert.All(
            CapabilityPolicy.Rules.Where(rule => rule.AllowedRoles.Contains(CallerRole
                .CasePreparationAgent)),
            rule => Assert.Contains(rule.Effect,
                new[] { CapabilityEffect.Read, CapabilityEffect.Propose,
                    CapabilityEffect.Request }));

        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var awaiting = await harness.ReloadAsync(caseId);

        foreach (var action in new[] { "ApproveCase", "CreateContractor",
            "AcceptReview" })
        {
            Assert.False(CapabilityPolicy.IsAllowed(action,
                Agent,
                awaiting,
                out var refusal));
            Assert.Contains("not a registered capability",
                refusal,
                StringComparison.Ordinal);
        }

        // Nor can it answer an approval in its own name: the request was routed
        // to someone else.
        var approval = awaiting.CurrentApprovals.First();
        var callback = await harness.CallbackAsync(caseId,
            approval.ExternalReference,
            ApprovalOutcome.Approved,
            Agent.Name);

        Assert.Equal(ApprovalCallbackOutcome.Refused,
            callback.Outcome);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            (await harness.ReloadAsync(caseId)).Status);
    }

    [Fact]
    public async Task
        TheAgentRole_MayRecordProposalsOnlyWhileAnalyzingOrInReview()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var inReview = await harness.CreateCaseInManualReviewAsync(TestRequests.ThreeDocumentRequest());
        var awaiting = await harness.CreateCaseAwaitingApprovalAsync(TestRequests
            .ThreeDocumentRequest() with
        {
            SubcontractorFullName = "Elin Sandberg",
            SubcontractorCompanyName = "Sandberg Data AB",
            SubcontractorEmail = "elin@sandberg.example"
        });
        var needsAttention = await harness
            .CreateCaseWithAnalysisUnavailableAsync(TestRequests.ThreeDocumentRequest());

        await using var context = harness.CreateContext();
        var registry = harness.CreateCapabilityRegistry(context,
            Agent);

        var allowed = CapabilityCalls.Parse(await registry.InvokeAsync(
            CapabilityNames.RecordAnalysisProposal,
            CapabilityCalls.Arguments(inReview)));
        Assert.Equal("Completed",
            allowed.GetProperty("outcome").GetString());

        foreach (var caseId in new[] { awaiting, needsAttention })
        {
            var refused = CapabilityCalls.Parse(await registry.InvokeAsync(
                CapabilityNames.RecordAnalysisProposal,
                CapabilityCalls.Arguments(caseId)));

            Assert.Equal("Rejected",
                refused.GetProperty("outcome").GetString());
            Assert.Contains("is not allowed while case",
                refused.GetProperty("reason").GetString(),
                StringComparison.Ordinal);
        }

        Assert.DoesNotContain((await harness.ReloadAsync(awaiting)).CandidateFacts,
            fact => fact.ProposedBy == Agent.Name);
        Assert.DoesNotContain((await harness.ReloadAsync(needsAttention)).CandidateFacts,
            fact => fact.ProposedBy == Agent.Name);
    }

    [Fact]
    public async Task TheAgentRole_CannotTakeAnyRecoveryAction()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseWithAnalysisUnavailableAsync(TestRequests
            .ThreeDocumentRequest());

        await using (var context = harness.CreateContext())
        {
            var recovery = harness.CreateRecoveryService(context,
                Agent);

            foreach (var attempt in new Func<Task<Application.Recovery
                .RecoveryResult>>[]
                     {
                         () => recovery.ReviewManuallyAsync(caseId,
                             "The coordinator thinks it is fine."),
                         () => recovery.RetryHandoffAsync(caseId,
                             "The coordinator thinks it is fine."),
                         () => recovery.RequestApprovalAgainAsync(caseId,
                             "The coordinator thinks it is fine."),
                         () => recovery.RejectAsync(caseId,
                             "The coordinator thinks it is fine.")
                     })
            {
                var result = await attempt();

                Assert.Equal(RecoveryOutcome.Refused,
                    result.Outcome);
                Assert.Contains("case-preparation agent role may not take",
                    result.Detail,
                    StringComparison.Ordinal);
            }
        }

        var after = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsAttention,
            after.Status);
        Assert.Equal(4,
            after.RecoveryActions.Count(action => action.Outcome == RecoveryOutcome.Refused && action
                .ActorName == Agent.Name));
    }
}
