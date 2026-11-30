namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Evidence that an analysis result reached this case, and what the case did
/// with it.
/// Results that were stale or unusable are recorded here too, because "we saw
/// it and
/// did not apply it" is exactly what a reviewer needs to know.
/// </summary>
public sealed class AnalysisRun
{
    private AnalysisRun()
    {
    }

    internal AnalysisRun(Guid onboardingCaseId,
        Guid supportingDocumentId,
        string resultId,
        int producedForVersion,
        int caseVersion,
        string modelId,
        DateTimeOffset recordedAt,
        AnalysisOutcome outcome,
        string? detail)
    {
        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        SupportingDocumentId = supportingDocumentId;
        ResultId = Guard.NotBlank(resultId);
        ProducedForVersion = producedForVersion;
        CaseVersion = caseVersion;
        ModelId = Guard.NotBlank(modelId);
        RecordedAt = recordedAt;
        Outcome = outcome;
        Detail = detail;
    }

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    public Guid SupportingDocumentId { get; private set; }

    /// <summary>The idempotency key: this document, analysed for that version
    /// of the case.</summary>
    public string ResultId { get; private set; } = string.Empty;

    public int ProducedForVersion { get; private set; }

    /// <summary>The version the case was on when the result arrived.</summary>
    public int CaseVersion { get; private set; }

    public string ModelId { get; private set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; private set; }

    public AnalysisOutcome Outcome { get; private set; }

    public string? Detail { get; private set; }
}
