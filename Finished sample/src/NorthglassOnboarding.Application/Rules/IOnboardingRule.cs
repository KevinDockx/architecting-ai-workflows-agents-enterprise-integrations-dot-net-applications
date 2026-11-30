using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Rules;

/// <summary>
/// One business rule. A rule compares values; it never needs judgment, so it
/// never
/// depends on any. A rule stated in a prompt is a request. A rule here is
/// enforced.
/// </summary>
public interface IOnboardingRule
{
    string RuleId { get; }

    IEnumerable<RuleFinding> Evaluate(RuleEvaluationContext context);
}

/// <summary>
/// Everything a rule is allowed to look at: what a person submitted, the
/// engagement
/// reference data, what the contractor registry already holds for this
/// subcontractor,
/// and whatever the model proposed. Candidate facts are evidence to be checked,
/// not
/// trusted input. Anything that needs a call to another system is looked up
/// before the
/// rules run, so every rule stays synchronous and deterministic.
/// </summary>
public sealed record RuleEvaluationContext(OnboardingCase Case,
    Engagement? Engagement,
    IReadOnlyList<RegisteredContractor>? RegisteredContractors = null)
{
    public IEnumerable<string> CandidateValues(CandidateFactType factType) =>
        Case.CandidateFacts
            .Where(fact => fact.FactType == factType)
            .Select(fact => fact.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>The first candidate fact of this type with this value, to say
    /// where a value came from.</summary>
    public CandidateFact? CandidateFact(CandidateFactType factType,
        string value) =>
        Case.CandidateFacts.FirstOrDefault(fact =>
            fact.FactType == factType && string.Equals(fact.Value,
                value,
                StringComparison.OrdinalIgnoreCase));

    /// <summary>Where a candidate fact came from, in words a reviewer can
    /// check.</summary>
    public string SourceOf(CandidateFact? fact)
    {
        if (fact is null)
        {
            return "the supporting documents";
        }

        var document = Case.Documents.FirstOrDefault(candidate => candidate.Id == fact
            .SupportingDocumentId);
        var documentName = document is null ? "an unknown document" : document
            .FileName;
        return $"{documentName}, proposed by {fact.ProposedBy}";
    }
}
