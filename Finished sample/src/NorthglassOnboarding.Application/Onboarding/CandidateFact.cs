namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// A value proposed after reading one supporting document. A candidate fact
/// never
/// replaces what the engagement manager submitted; it sits beside it so a
/// person can
/// compare the two. Every candidate fact carries its provenance: how it
/// arrived, who
/// proposed it, which model produced it when one did, when, from which
/// document, and
/// for which version of the case.
/// </summary>
public sealed class CandidateFact
{
    private CandidateFact()
    {
    }

    private CandidateFact(Guid onboardingCaseId,
        Guid supportingDocumentId,
        CandidateFactType factType,
        string value,
        CandidateFactSource source,
        string proposedBy,
        string? modelId,
        DateTimeOffset proposedAt,
        int caseVersion)
    {
        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        SupportingDocumentId = supportingDocumentId;
        FactType = factType;
        Value = Guard.NotBlank(value);
        Source = source;
        ProposedBy = Guard.NotBlank(proposedBy);
        ModelId = modelId is null ? null : Guard.NotBlank(modelId);
        ProposedAt = proposedAt;
        CaseVersion = caseVersion;
    }

    /// <summary>A value the document analysis produced. The model proposed it,
    /// so the model is named twice.</summary>
    internal static CandidateFact FromModelAnalysis(Guid onboardingCaseId,
        Guid supportingDocumentId,
        CandidateFactType factType,
        string value,
        string modelId,
        DateTimeOffset proposedAt,
        int caseVersion) =>
        new(onboardingCaseId,
            supportingDocumentId,
            factType,
            value,
            CandidateFactSource.ModelAnalysis,
            proposedBy: Guard.NotBlank(modelId),
            modelId,
            proposedAt,
            caseVersion);

    /// <summary>
    /// A value recorded through a capability call on behalf of <paramref
    /// name="proposedBy"/>.
    /// <paramref name="modelId"/> names the model that made the call, when a
    /// model made it.
    /// </summary>
    internal static CandidateFact FromCapabilityCall(Guid onboardingCaseId,
        Guid supportingDocumentId,
        CandidateFactType factType,
        string value,
        string proposedBy,
        string? modelId,
        DateTimeOffset proposedAt,
        int caseVersion) =>
        new(onboardingCaseId,
            supportingDocumentId,
            factType,
            value,
            CandidateFactSource.CapabilityCall,
            proposedBy,
            modelId,
            proposedAt,
            caseVersion);

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    public Guid SupportingDocumentId { get; private set; }

    public CandidateFactType FactType { get; private set; }

    public string Value { get; private set; } = string.Empty;

    /// <summary>How the value reached the case.</summary>
    public CandidateFactSource Source { get; private set; }

    /// <summary>The caller for a capability call; the model identifier for
    /// model analysis.</summary>
    public string ProposedBy { get; private set; } = string.Empty;

    /// <summary>The model that produced the value. Null when no model was
    /// involved.</summary>
    public string? ModelId { get; private set; }

    public DateTimeOffset ProposedAt { get; private set; }

    public int CaseVersion { get; private set; }
}
