using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Rules;

/// <summary>
/// Runs the onboarding rule set. The engine knows nothing about models, prompts
/// or
/// responses, so the exceptions it produces are the same whether a model was
/// involved
/// or not.
/// </summary>
public sealed class OnboardingRuleEngine
{
    private readonly IReadOnlyList<IOnboardingRule> _rules;

    public OnboardingRuleEngine()
        : this([
            new RequiredDocumentsRule(),
            new AgreedRateWithinMaximumRule(),
            new InsuranceValidThroughEngagementRule(),
            new RequesterIsNotApproverRule(),
            new SubcontractorNotRegisteredRule()
        ])
    {
    }

    public OnboardingRuleEngine(IReadOnlyList<IOnboardingRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules;
    }

    public IReadOnlyList<string> RuleIds => [.. _rules.Select(rule => rule.RuleId)];

    public IReadOnlyList<RuleFinding> Evaluate(OnboardingCase onboardingCase,
        Engagement? engagement,
        IReadOnlyList<RegisteredContractor>? registeredContractors = null)
    {
        ArgumentNullException.ThrowIfNull(onboardingCase);

        var context = new RuleEvaluationContext(onboardingCase,
            engagement,
            registeredContractors);

        return [.. _rules.SelectMany(rule => rule.Evaluate(context))];
    }
}
