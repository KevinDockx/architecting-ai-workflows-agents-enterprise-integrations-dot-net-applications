namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>One named value the model proposed, already validated and
/// normalised.</summary>
public sealed record ProposedFact(CandidateFactType FactType,
    string Value);

/// <summary>
/// One analysis result offered to a case. <paramref name="ResultId"/> makes the
/// result
/// idempotent and <paramref name="ProducedForVersion"/> makes it refusable when
/// the
/// case has moved on since the analysis started.
/// </summary>
public sealed record AnalysisResultRecord(string ResultId,
    Guid SupportingDocumentId,
    int ProducedForVersion,
    string ModelId,
    DateTimeOffset ProducedAt,
    IReadOnlyList<ProposedFact> Facts,
    string? RejectionReason)
{
    public static string IdFor(Guid supportingDocumentId,
        int caseVersion) =>
        $"{supportingDocumentId:N}:v{caseVersion}";
}

/// <summary>
/// One exception a deterministic rule detected on a case. When the finding is a
/// conflict, it
/// carries both sides: what a person submitted, and the value it disagrees with
/// and where that
/// value came from.
/// </summary>
public sealed record RuleFinding(string RuleId,
    CaseExceptionSeverity Severity,
    string Description,
    string? SubmittedValue = null,
    string? FoundValue = null,
    string? FoundIn = null);
