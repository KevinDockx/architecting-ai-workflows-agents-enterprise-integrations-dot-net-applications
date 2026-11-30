using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Rules;

/// <summary>
/// The subcontractor must not already be in the contractor registry. Creating
/// them again
/// would give finance two records for one person, so a match is blocking, and
/// the routing
/// table sends it to finance, who own the registry.
/// </summary>
public sealed class SubcontractorNotRegisteredRule : IOnboardingRule
{
    public string RuleId => "ALREADY-REGISTERED";

    public IEnumerable<RuleFinding> Evaluate(RuleEvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        foreach (var match in context.RegisteredContractors ?? [])
        {
            yield return new RuleFinding(RuleId,
                CaseExceptionSeverity.Blocking,
                $"{context.Case.SubcontractorFullName} is already registered as {match.ContractorId} " +
                $"({match.Status}). Creating the contractor again would register the same person twice.",
                SubmittedValue: $"{context.Case.SubcontractorFullName}, " +
                    $"{context.Case.SubcontractorCompanyName}, {context.Case.SubcontractorEmail}",
                FoundValue: $"{match.ContractorId}: {match.FullName}, {match.CompanyName}, {match.Email}",
                FoundIn: "the contractor registry");
        }
    }
}
