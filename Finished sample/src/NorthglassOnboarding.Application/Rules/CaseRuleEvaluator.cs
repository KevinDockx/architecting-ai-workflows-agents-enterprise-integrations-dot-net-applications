using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Rules;

/// <summary>
/// Gathers what the rules may look at for one case, then runs them. The
/// engagement and the
/// registry lookup are fetched here, before any rule runs, so the rules
/// themselves stay
/// synchronous and deterministic. Analysis, manual review and a proposal
/// recorded during review
/// all come through here, so a case gets the same findings whether or not a
/// model read its documents.
/// </summary>
public sealed class CaseRuleEvaluator(IEngagementRepository engagements,
    IContractorRegistry registry,
    OnboardingRuleEngine rules)
{
    public async Task<IReadOnlyList<RuleFinding>> EvaluateAsync(OnboardingCase onboardingCase,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onboardingCase);

        var engagement = await engagements.FindAsync(onboardingCase.EngagementId,
            cancellationToken);
        var registered = await registry.FindAsync(new ContractorLookup(onboardingCase.SubcontractorFullName,
            onboardingCase.SubcontractorCompanyName,
            onboardingCase.SubcontractorEmail),
            cancellationToken);

        return rules.Evaluate(onboardingCase,
            engagement,
            registered);
    }

    /// <summary>
    /// A candidate fact was recorded on a case in review, after its rules had
    /// run. They run again
    /// here, before anything is saved, so the new value cannot slip past a rule
    /// that already ran.
    /// On a case in any other status there is nothing to refresh, and this
    /// returns null: while the
    /// case is Analyzing, completing the analysis runs the rules anyway.
    /// </summary>
    public async Task<FindingsRefresh?> RefreshAsync(OnboardingCase onboardingCase,
        DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onboardingCase);

        if (onboardingCase.Status != OnboardingStatus.NeedsReview)
        {
            return null;
        }

        var findings = await EvaluateAsync(onboardingCase,
            cancellationToken);
        return onboardingCase.RefreshFindings(findings,
            at);
    }
}
