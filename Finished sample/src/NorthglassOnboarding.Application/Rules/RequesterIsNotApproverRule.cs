using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Rules;

/// <summary>
/// Whoever submits a case may not also be the person who approves the
/// engagement it
/// belongs to. Authority questions are answered in code, never by a model.
/// </summary>
public sealed class RequesterIsNotApproverRule : IOnboardingRule
{
    public string RuleId => "SEGREGATION-OF-DUTIES";

    public IEnumerable<RuleFinding> Evaluate(RuleEvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Engagement is not { } engagement)
        {
            yield break;
        }

        if (PersonNames.IsSamePerson(context.Case.CreatedBy,
            engagement.EngagementOwner))
        {
            yield return new RuleFinding(RuleId,
                CaseExceptionSeverity.Blocking,
                $"{context.Case.CreatedBy} submitted this case and also owns engagement " +
                    $"{engagement.EngagementId}, " +
                "so the same person would request and approve it.",
                SubmittedValue: context.Case.CreatedBy,
                FoundValue: engagement.EngagementOwner,
                FoundIn: $"the owner of engagement {engagement.EngagementId}");
        }
    }
}
