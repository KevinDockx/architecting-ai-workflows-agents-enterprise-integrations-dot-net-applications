using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

/// <summary>Work that never completes is reminded, escalated, and handed to a
/// person, at configured points.</summary>
public class ApprovalDeadlineTests
{
    private const string OperationsLead = "Ruth Calloway (operations lead)";

    [Fact]
    public async Task
        AnUnansweredApproval_IsReminded_Escalated_AndExpires_AtTheConfiguredPoints()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        harness.Approvals.ReminderAfter = TimeSpan.FromSeconds(20);
        harness.Approvals.EscalateAfter = TimeSpan.FromSeconds(40);
        harness.Approvals.ExpireAfter = TimeSpan.FromSeconds(60);
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());

        harness.Time.Advance(TimeSpan.FromSeconds(19));
        Assert.Empty(await CheckAsync(harness));

        harness.Time.Advance(TimeSpan.FromSeconds(1));
        var reminders = await CheckAsync(harness);
        Assert.Equal(2,
            reminders.Count);
        Assert.All(reminders,
            e => Assert.Equal(ApprovalFollowUpKind.Reminder,
                e.Kind));
        Assert.Empty(await CheckAsync(harness));

        harness.Time.Advance(TimeSpan.FromSeconds(20));
        var escalations = await CheckAsync(harness);
        Assert.Equal(2,
            escalations.Count);
        Assert.All(escalations,
            e => Assert.Equal(ApprovalFollowUpKind.Escalation,
                e.Kind));

        var escalated = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.AwaitingApproval,
            escalated.Status);
        Assert.All(escalated.ApprovalFollowUps.Where(f => f.Kind == ApprovalFollowUpKind.Escalation),
            f => Assert.Equal(OperationsLead,
                f.Recipient));
        Assert.Equal(escalated.Approvals.Select(a => a.ApproverName).Order(),
            escalated.ApprovalFollowUps.Where(f => f.Kind == ApprovalFollowUpKind.Reminder).Select(f => f
                .Recipient).Order());

        harness.Time.Advance(TimeSpan.FromSeconds(20));
        var expiries = await CheckAsync(harness);
        Assert.Equal(2,
            expiries.Count);

        var expired = await harness.ReloadAsync(caseId);
        Assert.Equal(OnboardingStatus.NeedsAttention,
            expired.Status);
        Assert.Equal(AttentionReason.ApprovalExpired,
            expired.AttentionReason);
        Assert.All(expired.Approvals,
            a => Assert.Equal(ApprovalStatus.Expired,
                a.Status));

        var exception = Assert.Single(expired.Exceptions,
            e => e.RuleId == OnboardingCase.ApprovalExpiredRuleId);
        Assert.Equal(CaseExceptionSeverity.Blocking,
            exception.Severity);
        Assert.Equal(CallerRole.OperationsReviewer,
            exception.OwnerRole);
        Assert.Contains("expired without an answer",
            exception.Description);

        // Each follow-up is recorded once, and nothing more happens once the
        // case has stopped.
        harness.Time.Advance(TimeSpan.FromDays(1));
        Assert.Empty(await CheckAsync(harness));
        Assert.Equal(6,
            (await harness.ReloadAsync(caseId)).ApprovalFollowUps.Count);
    }

    [Fact]
    public async Task TheEscalationContact_MayDecideAnEscalatedApproval()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseAwaitingApprovalAsync(TestRequests.ThreeDocumentRequest());
        var engagement = (await harness.ReloadAsync(caseId)).CurrentApprovals.Single(a => a
            .DecisionType == DecisionType.EngagementApproval);

        var beforeEscalation = await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            OperationsLead);
        Assert.Equal(ApprovalCallbackOutcome.Refused,
            beforeEscalation.Outcome);

        harness.Time.Advance(harness.Approvals.EscalateAfter);
        await CheckAsync(harness);

        var afterEscalation = await harness.CallbackAsync(caseId,
            engagement.ExternalReference,
            ApprovalOutcome.Approved,
            OperationsLead);
        Assert.Equal(ApprovalCallbackOutcome.Applied,
            afterEscalation.Outcome);
    }

    private static async Task<IReadOnlyList<ApprovalDeadlineEvent>> CheckAsync(OnboardingTestHarness
        harness)
    {
        await using var context = harness.CreateContext();
        return await harness.CreateDeadlineService(context).CheckAsync();
    }
}
