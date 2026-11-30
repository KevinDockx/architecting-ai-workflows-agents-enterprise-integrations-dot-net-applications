using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>
/// The two writes a capability may make, checked and applied in one place. The
/// <see cref="RecordAnalysisProposal"/> and <see cref="RequestHumanReview"/>
/// capabilities use
/// them, and so does the review package a coordinator run hands back, so a
/// value proposed by an
/// agent goes through exactly the same checks as a value proposed by a person.
/// </summary>
internal static class CapabilityWrites
{
    public const int MaximumReasonLength = 500;

    /// <summary>
    /// Checks one proposed value against the case: the document must be on it,
    /// and the value must
    /// pass the same plausibility checks and normalisation as a full analysis
    /// result.
    /// </summary>
    public static bool TryPrepareProposal(OnboardingCase onboardingCase,
        DocumentType documentType,
        CandidateFactType field,
        string? value,
        out PreparedProposal proposal,
        out string refusal)
    {
        proposal = default;
        refusal = string.Empty;

        var document = onboardingCase.Documents.FirstOrDefault(candidate => candidate
            .DocumentType == documentType);
        if (document is null)
        {
            refusal = $"Case {onboardingCase.Reference} has no {documentType} document.";
            return false;
        }

        var validation = AnalysisResultValidator.ValidateProposal(field,
            value);
        if (!validation.IsUsable)
        {
            refusal = validation.RejectionReason;
            return false;
        }

        proposal = new PreparedProposal(document,
            validation.Facts[
                0
            ]);
        return true;
    }

    /// <summary>
    /// The only write a proposal can make. The aggregate method it calls adds a
    /// candidate fact and
    /// nothing else: no submitted value, no status, no version. On a case in
    /// review the caller then
    /// runs the rules again through <see
    /// cref="Rules.CaseRuleEvaluator.RefreshAsync"/> before saving.
    /// </summary>
    public static void ApplyProposal(OnboardingCase onboardingCase,
        PreparedProposal proposal,
        string proposedBy,
        DateTimeOffset at,
        string? modelId = null) =>
        onboardingCase.RecordProposal(proposal.Document.Id,
            proposal.Fact,
            proposedBy,
            at,
            modelId);

    public static bool TryPrepareReviewReason(string? reason,
        out string trimmed,
        out string refusal)
    {
        trimmed = string.Empty;
        refusal = string.Empty;

        if (string.IsNullOrWhiteSpace(reason))
        {
            refusal = "A review request needs a reason.";
            return false;
        }

        trimmed = reason.Trim();
        if (trimmed.Length > MaximumReasonLength)
        {
            refusal =
                $"A review reason can be at most {MaximumReasonLength} characters.";
            return false;
        }

        return true;
    }

    public static string DescribeProposal(PreparedProposal proposal) =>
        $"Recorded candidate {proposal.Fact.FactType} '{proposal.Fact.Value}' from the " +
            $"{proposal.Document.DocumentType}. Submitted values unchanged.";
}

/// <summary>A proposal that passed its checks: the document it belongs to, and
/// the normalised value.</summary>
internal readonly record struct PreparedProposal(SupportingDocument Document,
    ProposedFact Fact);
