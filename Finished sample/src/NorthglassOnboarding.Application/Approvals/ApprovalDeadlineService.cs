using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Reviewers;

namespace NorthglassOnboarding.Application.Approvals;

/// <summary>
/// Checks every case waiting for approval against its deadlines. The case
/// decides what is
/// due; this only supplies the time and the escalation contact from the
/// directory, and saves.
/// If another writer, such as an approval callback, saved the case in the
/// meantime, this check
/// is dropped and the next one, a few seconds later, decides from the stored
/// case.
/// </summary>
public sealed class ApprovalDeadlineService(IOnboardingCaseRepository cases,
    IReviewerDirectory directory,
    TimeProvider timeProvider)
{
    /// <summary>The role overdue approvals are escalated to.</summary>
    public const CallerRole EscalationRole = CallerRole.OperationsLead;

    public async Task<IReadOnlyList<ApprovalDeadlineEvent>> CheckAsync(CancellationToken cancellationToken =
        default)
    {
        var events = new List<ApprovalDeadlineEvent>();
        var waiting = await cases.ListIdsByStatusAsync(OnboardingStatus.AwaitingApproval,
            cancellationToken);
        if (waiting.Count == 0)
        {
            return events;
        }

        var contact = await directory.FindForRoleAsync(EscalationRole,
            cancellationToken);
        var escalationContact = contact?.DisplayName ?? $"the {CallerRoleNames.Display(EscalationRole)}";

        foreach (var caseId in waiting)
        {
            var onboardingCase = await cases.FindAsync(caseId,
                cancellationToken);
            if (onboardingCase is null)
            {
                continue;
            }

            var recorded = onboardingCase.CheckApprovalDeadlines(timeProvider.GetUtcNow(),
                escalationContact);
            if (recorded.Count == 0)
            {
                continue;
            }

            try
            {
                await cases.SaveChangesAsync(cancellationToken);
            }
            catch (ConcurrentCaseUpdateException)
            {
                continue;
            }

            events.AddRange(recorded.Select(followUp => new ApprovalDeadlineEvent(onboardingCase.Id,
                onboardingCase.Reference,
                followUp.Kind,
                followUp.Detail)));
        }

        return events;
    }
}

public sealed record ApprovalDeadlineEvent(Guid CaseId,
    string CaseReference,
    ApprovalFollowUpKind Kind,
    string Detail);
