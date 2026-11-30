using System.Globalization;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Reviewers;

namespace NorthglassOnboarding.Application.Approvals;

/// <summary>
/// Works out which approvals a case needs and requests them. Which approvals
/// are needed is
/// derived deterministically from the case; who approves comes from the
/// directory. Every
/// approver is checked before the platform is asked for anything, so a refused
/// request leaves
/// nothing behind. Each reference the platform returns is recorded on the case
/// at once,
/// because it is the only way a callback can find its way back.
/// </summary>
public sealed class ApprovalRequester(IOnboardingCaseRepository cases,
    IEngagementRepository engagements,
    IReviewerDirectory directory,
    IApprovalGateway gateway,
    ApprovalOptions options)
{
    /// <summary>Engagement approval always; finance approval when the agreed
    /// rate exceeds the threshold.</summary>
    public static IReadOnlyList<DecisionType> RequiredFor(OnboardingCase onboardingCase,
        ApprovalOptions options)
    {
        ArgumentNullException.ThrowIfNull(onboardingCase);
        ArgumentNullException.ThrowIfNull(options);

        return onboardingCase.AgreedRate > options.FinanceRateThreshold
            ? [DecisionType.EngagementApproval, DecisionType.FinanceApproval]
            : [DecisionType.EngagementApproval];
    }

    /// <summary>Requests every required approval for the version the case is on
    /// now. The caller saves.</summary>
    // A deliberate trade-off against the outbox used for contractor creation:
    // the platform is called
    // synchronously, before saving, so the reference is recorded together with
    // the request. If the
    // platform is unavailable, the accept fails and can be retried. A request
    // the platform received
    // but the case never saved has no stored reference, so its callback is
    // refused.
    public async Task<IReadOnlyList<CaseApproval>> RequestAsync(OnboardingCase onboardingCase,
        DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onboardingCase);

        var approvers = new List<(DecisionType Type,
            DirectoryPerson Approver)>();
        foreach (var decisionType in RequiredFor(onboardingCase,
            options))
        {
            var approver = await FindApproverAsync(onboardingCase,
                decisionType,
                cancellationToken);
            if (PersonNames.IsSamePerson(approver.DisplayName,
                onboardingCase.CreatedBy))
            {
                throw new DecisionRefusedException($"{onboardingCase.CreatedBy} requested case " +
                    $"{onboardingCase.Reference} and would also be asked " +
                    $"for its {Describe(decisionType)}. The requester may not approve their own case.");
            }

            approvers.Add((decisionType, approver));
        }

        var recorded = new List<CaseApproval>();
        foreach (var (decisionType, approver) in approvers)
        {
            var reference = await gateway.RequestApprovalAsync(new ApprovalRequest(onboardingCase.Id,
                onboardingCase.Version,
                onboardingCase.Reference,
                approver.DisplayName,
                approver.Email,
                Summary(onboardingCase,
                    decisionType)),
                cancellationToken);

            if (await cases.FindByApprovalReferenceAsync(reference.ExternalReference,
                cancellationToken) is { } holder
                && holder.Id != onboardingCase.Id)
            {
                throw new DecisionRefusedException($"The approval platform returned " +
                    $"{reference.ExternalReference}, which already belongs to case {holder.Reference}. " +
                    "A reference has to identify exactly one request.");
            }

            recorded.Add(onboardingCase.RecordApprovalRequest(decisionType,
                approver.DisplayName,
                approver.Email,
                reference.ExternalReference,
                options.Deadlines,
                at));
        }

        return recorded;
    }

    private async Task<DirectoryPerson> FindApproverAsync(OnboardingCase onboardingCase,
        DecisionType decisionType,
        CancellationToken cancellationToken)
    {
        if (decisionType == DecisionType.FinanceApproval)
        {
            return await directory.FindForRoleAsync(CallerRole.FinanceApprover,
                cancellationToken)
                ?? throw new DecisionRefusedException("The directory has no finance approver.");
        }

        var engagement = await engagements.FindAsync(onboardingCase.EngagementId,
            cancellationToken)
            ?? throw new DecisionRefusedException($"Engagement {onboardingCase.EngagementId} does not " +
                $"exist.");

        return await directory.FindByNameAsync(engagement.EngagementOwner,
            cancellationToken)
            ?? throw new DecisionRefusedException($"The directory has no entry for " +
                $"{engagement.EngagementOwner}, who owns engagement {engagement.EngagementId}.");
    }

    private static string Summary(OnboardingCase onboardingCase,
        DecisionType decisionType) =>
        $"{char.ToUpperInvariant(Describe(decisionType)[0])}{Describe(decisionType)[1..]} for " +
            $"{onboardingCase.Reference}: " +
        $"{onboardingCase.SubcontractorFullName} ({onboardingCase.SubcontractorCompanyName}) as " +
            $"{onboardingCase.ProposedRole} " +
        $"on {onboardingCase.EngagementId} at " +
            $"{onboardingCase.AgreedRate.ToString("0.##", CultureInfo.InvariantCulture)} a day, " +
        $"{onboardingCase.StartDate:yyyy-MM-dd} to {onboardingCase.EndDate:yyyy-MM-dd}. Case version " +
            $"{onboardingCase.Version}.";

    private static string Describe(DecisionType decisionType) =>
        decisionType == DecisionType.FinanceApproval ? "finance approval"
            : "engagement approval";
}
