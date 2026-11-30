using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Rules;

/// <summary>
/// Every case needs all three supporting documents. This counts what the
/// engagement
/// manager actually attached, not what the model thought it was reading.
/// </summary>
public sealed class RequiredDocumentsRule : IOnboardingRule
{
    private static readonly DocumentType[] Required =
    [
        DocumentType.SkillsProfile,
        DocumentType.StatementOfWork,
        DocumentType.InsuranceCertificate
    ];

    public string RuleId => "DOC-REQUIRED";

    public IEnumerable<RuleFinding> Evaluate(RuleEvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        foreach (var documentType in Required)
        {
            if (!context.Case.Documents.Any(document => document.DocumentType == documentType))
            {
                yield return new RuleFinding(RuleId,
                    CaseExceptionSeverity.Blocking,
                    $"The case has no {Describe(documentType)}.");
            }
        }
    }

    private static string Describe(DocumentType documentType) => documentType switch
    {
        DocumentType.SkillsProfile => "skills profile",
        DocumentType.StatementOfWork => "statement of work",
        DocumentType.InsuranceCertificate => "insurance certificate",
        _ => "document"
    };
}
