using System.Globalization;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Rules;

/// <summary>
/// The agreed rate has to sit inside the engagement maximum. The submitted rate
/// is
/// checked on every case; any rate the model found in a document is checked as
/// well,
/// because a document that quotes a higher rate is exactly what a reviewer must
/// see.
/// </summary>
public sealed class AgreedRateWithinMaximumRule : IOnboardingRule
{
    public string RuleId => "RATE-MAXIMUM";

    public IEnumerable<RuleFinding> Evaluate(RuleEvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Engagement is not { } engagement)
        {
            yield break;
        }

        var maximum = engagement.MaximumRate;

        if (context.Case.AgreedRate > maximum)
        {
            yield return new RuleFinding(RuleId,
                CaseExceptionSeverity.Blocking,
                $"The submitted daily rate of {Format(context.Case.AgreedRate)} exceeds the maximum of " +
                $"{Format(maximum)} for engagement {engagement.EngagementId}.",
                SubmittedValue: Format(context.Case.AgreedRate),
                FoundValue: Format(maximum),
                FoundIn: $"the maximum daily rate for engagement {engagement.EngagementId}");
        }

        foreach (var value in context.CandidateValues(CandidateFactType.DailyRate))
        {
            if (!decimal.TryParse(value,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var documentRate))
            {
                continue;
            }

            var source = context.SourceOf(context.CandidateFact(CandidateFactType.DailyRate,
                value));

            if (documentRate > maximum)
            {
                yield return new RuleFinding(RuleId,
                    CaseExceptionSeverity.Blocking,
                    $"A daily rate of {Format(documentRate)} found in the supporting documents exceeds " +
                        $"the " +
                    $"maximum of {Format(maximum)} for engagement {engagement.EngagementId}.",
                    SubmittedValue: Format(context.Case.AgreedRate),
                    FoundValue: Format(documentRate),
                    FoundIn: source);
            }
            else if (documentRate != context.Case.AgreedRate)
            {
                yield return new RuleFinding(RuleId,
                    CaseExceptionSeverity.Warning,
                    $"A daily rate of {Format(documentRate)} found in the supporting documents does not " +
                        $"match " +
                    $"the submitted rate of {Format(context.Case.AgreedRate)}.",
                    SubmittedValue: Format(context.Case.AgreedRate),
                    FoundValue: Format(documentRate),
                    FoundIn: source);
            }
        }
    }

    private static string Format(decimal rate) => rate.ToString("0.##",
        CultureInfo.InvariantCulture);
}
