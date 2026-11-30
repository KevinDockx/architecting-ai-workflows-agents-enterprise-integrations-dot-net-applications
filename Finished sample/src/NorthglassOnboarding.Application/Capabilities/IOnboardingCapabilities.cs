using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>
/// The capabilities a model may select, in plain C#. Every one takes the case
/// it acts on
/// and returns a bounded snapshot rather than an entity, because whatever a
/// capability
/// returns becomes context, and context is authority in disguise.
/// Nothing here creates a contractor or completes an approval.
/// </summary>
public interface IOnboardingCapabilities
{
    Task<CapabilityResult<EngagementRequirements>>
        GetEngagementRequirementsAsync(Guid caseId,
            CancellationToken cancellationToken = default);

    Task<CapabilityResult<ExistingContractorCheck>> FindExistingContractorAsync(Guid caseId,
        CancellationToken cancellationToken = default);

    Task<CapabilityResult<AnalyzedDocument>> AnalyzeSupportingDocumentAsync(Guid caseId,
        DocumentType documentType,
        CancellationToken cancellationToken = default);

    Task<CapabilityResult<RecordedProposal>> RecordAnalysisProposalAsync(Guid caseId,
        DocumentType documentType,
        CandidateFactType field,
        string value,
        CancellationToken cancellationToken = default);

    Task<CapabilityResult<ReviewRequested>> RequestHumanReviewAsync(Guid caseId,
        string reason,
        CancellationToken cancellationToken = default);
}
