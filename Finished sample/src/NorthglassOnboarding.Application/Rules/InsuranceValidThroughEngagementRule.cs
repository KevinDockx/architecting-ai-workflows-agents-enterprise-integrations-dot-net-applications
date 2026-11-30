using System.Globalization;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Rules;

/// <summary>
/// Insurance has to cover the whole engagement, and only a person can confirm
/// that it does.
/// A proposed expiry date can make this rule stricter, never looser: a date
/// before the
/// engagement end is a blocking exception, and in every other case, including
/// when nothing
/// was proposed, a reviewer has to check the certificate and resolve the
/// exception with what
/// they found. Silence is not evidence, and neither is a model.
/// </summary>
public sealed class InsuranceValidThroughEngagementRule : IOnboardingRule
{
    public const string UnconfirmedRuleId = "INSURANCE-UNCONFIRMED";

    private const string DateFormat = "yyyy-MM-dd";

    public string RuleId => "INSURANCE-COVERAGE";

    public IEnumerable<RuleFinding> Evaluate(RuleEvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var requiredThrough = context.Case.EndDate;
        var confirmCover =
            $"A reviewer must confirm that the insurance certificate covers the engagement through " +
                $"{Format(requiredThrough)}.";

        var candidates = context.Case.CandidateFacts
            .Where(fact => fact.FactType == CandidateFactType.InsuranceExpiryDate)
            .Select(fact => (Fact: fact, Date: TryParse(fact.Value)))
            .Where(candidate => candidate.Date is not null)
            .ToList();

        if (candidates.Count == 0)
        {
            yield return new RuleFinding(UnconfirmedRuleId,
                CaseExceptionSeverity.Blocking,
                $"{confirmCover} No insurance expiry date was proposed from the supporting documents.",
                SubmittedValue: Format(requiredThrough));
            yield break;
        }

        var earliest = candidates.MinBy(candidate => candidate.Date!.Value);
        var proposed = earliest.Date!.Value;
        var provenance = ProposedFrom(context.Case,
            earliest.Fact);

        if (proposed < requiredThrough)
        {
            yield return new RuleFinding(RuleId,
                CaseExceptionSeverity.Blocking,
                $"Insurance cover ends on {Format(proposed)}, before the engagement end date of " +
                    $"{Format(requiredThrough)}. " +
                $"The date was {provenance}.",
                SubmittedValue: Format(requiredThrough),
                FoundValue: Format(proposed),
                FoundIn: context.SourceOf(earliest.Fact));
            yield break;
        }

        yield return new RuleFinding(UnconfirmedRuleId,
            CaseExceptionSeverity.Blocking,
            $"{confirmCover} An expiry date of {Format(proposed)} was {provenance}; " +
            "it is unconfirmed until a person checks the certificate.",
            SubmittedValue: Format(requiredThrough),
            FoundValue: Format(proposed),
            FoundIn: context.SourceOf(earliest.Fact));
    }

    private static string ProposedFrom(OnboardingCase onboardingCase,
        CandidateFact fact)
    {
        var document = onboardingCase.Documents.FirstOrDefault(candidate => candidate.Id == fact
            .SupportingDocumentId);
        var proposer = fact.ModelId is { } modelId ? $"the model {modelId}"
            : fact.ProposedBy;
        return $"proposed by {proposer} from {document?.FileName ?? "an unknown document"}";
    }

    private static DateOnly? TryParse(string value) =>
        DateOnly.TryParseExact(value,
            DateFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date)
            ? date
            : null;

    private static string Format(DateOnly date) => date.ToString(DateFormat,
        CultureInfo.InvariantCulture);
}
