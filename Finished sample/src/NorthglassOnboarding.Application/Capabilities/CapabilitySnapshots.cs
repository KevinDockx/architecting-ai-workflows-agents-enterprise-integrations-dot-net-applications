using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>
/// What every capability hands back: the outcome, the bounded value when it
/// completed,
/// and the reason when it did not. A refusal is an answer the caller can read,
/// not an error.
/// </summary>
public sealed record CapabilityResult<T>(CapabilityOutcome Outcome,
    T? Value,
    string? Reason)
    where T : class
{
    public static CapabilityResult<T> Completed(T value) => new(CapabilityOutcome.Completed,
        value,
        null);

    public static CapabilityResult<T> Rejected(string reason) => new(CapabilityOutcome.Rejected,
        null,
        reason);

    public static CapabilityResult<T> Failed(string reason) => new(CapabilityOutcome.Failed,
        null,
        reason);
}

/// <summary>
/// The four things the analysis needs from an engagement. Not the client, not
/// the
/// engagement identifier, and nothing staffing adds to the record later.
/// </summary>
public sealed record EngagementRequirements(string AllowedRole,
    decimal MaximumRate,
    DateOnly EngagementEndDate,
    string EngagementOwner);

/// <summary>Whether the registry already knows this subcontractor, and under
/// which identifier.</summary>
public sealed record ExistingContractorCheck(bool AlreadyRegistered,
    IReadOnlyList<ContractorMatch> Matches);

/// <summary>A registry match without the tax reference, payment details or
/// contact data the registry holds.</summary>
public sealed record ContractorMatch(string ContractorId,
    string FullName,
    string CompanyName,
    string Status);

/// <summary>What one document states, as proposals. The document text itself
/// does not come back.</summary>
public sealed record AnalyzedDocument(DocumentType DocumentType,
    IReadOnlyList<ProposedFact> ProposedValues);

/// <summary>The candidate fact that was recorded, already normalised.</summary>
public sealed record RecordedProposal(DocumentType DocumentType,
    CandidateFactType Field,
    string Value);

/// <summary>A pending review request. It is a request, so it has no outcome
/// yet.</summary>
public sealed record ReviewRequested(DecisionOutcome Outcome,
    DateTimeOffset RequestedAt);
