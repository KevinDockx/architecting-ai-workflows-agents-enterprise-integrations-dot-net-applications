using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.AI;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Infrastructure.Capabilities;

/// <summary>
/// The whole model-callable surface, in one place. These five functions are
/// everything a
/// model can select. Contractor creation and approval completion are not here
/// at all, which
/// is a stronger boundary than refusing them at runtime: a capability that is
/// not registered
/// cannot be called, however the prompt is worded.
/// </summary>
internal sealed class OnboardingCapabilityRegistry : ICapabilitySurface
{
    private static readonly JsonSerializerOptions ResultFormat = new(AIJsonUtilities
        .DefaultOptions) { WriteIndented = true };

    public OnboardingCapabilityRegistry(IOnboardingCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        Functions =
        [
            AIFunctionFactory.Create(([Description(
                    "The onboarding case identifier."
                )] Guid caseId,
                CancellationToken cancellationToken) =>
                    capabilities.GetEngagementRequirementsAsync(caseId,
                        cancellationToken),
                name: CapabilityNames.GetEngagementRequirements,
                description: (
                    "Returns what the engagement on an onboarding case "
                    + "allows: the allowed role, the maximum "
                ) +
                             (
                                 "daily rate, the engagement end date "
                                 + "and the engagement owner. Reads only."
                             )),

            AIFunctionFactory.Create(([Description(
                    "The onboarding case identifier."
                )] Guid caseId,
                CancellationToken cancellationToken) =>
                    capabilities.FindExistingContractorAsync(caseId,
                        cancellationToken),
                name: CapabilityNames.FindExistingContractor,
                description: (
                    "Checks whether the subcontractor on an onboarding "
                    + "case is already in the contractor "
                ) +
                             (
                                 "registry and returns the matching "
                                 + "contractor identifiers and status. "
                                 + "Reads only."
                             )),

            AIFunctionFactory.Create(([Description(
                    "The onboarding case identifier."
                )] Guid caseId,
                [Description(
                    "Which supporting document to read."
                )] DocumentType documentType,
                CancellationToken cancellationToken) =>
                    capabilities.AnalyzeSupportingDocumentAsync(caseId,
                        documentType,
                        cancellationToken),
                name: CapabilityNames.AnalyzeSupportingDocument,
                description: (
                    "Reads one supporting document on an onboarding case "
                    + "and returns the values it states, "
                ) +
                             "as proposals. Records nothing."),

            AIFunctionFactory.Create(([Description(
                    "The onboarding case identifier."
                )] Guid caseId,
                [Description(
                    "The supporting document the value was read from."
                )] DocumentType documentType,
                [Description(
                    "Which value is being proposed."
                )] CandidateFactType field,
                [Description(
                    (
                     "The value as the document states it. Dates as "
                     + "yyyy-MM-dd, rates as a plain number."
                 )
                )] string value,
                CancellationToken cancellationToken) =>
                    capabilities.RecordAnalysisProposalAsync(caseId,
                        documentType,
                        field,
                        value,
                        cancellationToken),
                name: CapabilityNames.RecordAnalysisProposal,
                description: (
                    "Records one value read from a supporting document "
                    + "as a candidate fact for a reviewer "
                ) +
                             (
                                 "to check. It never changes a submitted "
                                 + "value or the case status."
                             )),

            AIFunctionFactory.Create(([Description(
                    "The onboarding case identifier."
                )] Guid caseId,
                [Description(
                    "Why a person should look at this case."
                )] string reason,
                CancellationToken cancellationToken) =>
                    capabilities.RequestHumanReviewAsync(caseId,
                        reason,
                        cancellationToken),
                name: CapabilityNames.RequestHumanReview,
                description: (
                    "Asks a person to review an onboarding case, with a "
                    + "reason. It creates a pending request "
                ) +
                             "and cannot accept, reject or approve anything.")
        ];
    }

    /// <summary>The functions handed to a model as tools. Nothing else is
    /// selectable.</summary>
    public IReadOnlyList<AIFunction> Functions { get; }

    public IReadOnlyList<CapabilityDescription> Capabilities =>
        [.. Functions.Select(function => new CapabilityDescription(function.Name,
            function.Description))];

    /// <summary>
    /// Calls a function exactly as the function-invoking chat client would
    /// after a tool call:
    /// by name, with the arguments bound from JSON. A capability binds only the
    /// arguments it
    /// declares and ignores anything else it is sent.
    /// </summary>
    public async Task<string> InvokeAsync(string capabilityName,
        IReadOnlyDictionary<string, string> arguments,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var function = Functions.FirstOrDefault(candidate => candidate.Name == capabilityName)
            ?? throw new KeyNotFoundException($"No capability named '{capabilityName}' is registered.");

        var result = await function.InvokeAsync(new AIFunctionArguments(arguments.ToDictionary(
            pair => pair.Key,
            object? (pair) => pair.Value)),
            cancellationToken);

        return JsonSerializer.Serialize(result,
            ResultFormat);
    }

    // REJECTED ALTERNATIVE. Kept only so the narrow contract above can be
    // compared with it.
    // It is never registered, and calling it is a compile error.
    //
    // This wide contract would have granted any engagement by identifier rather
    // than the one
    // on the case in hand, the client name and engagement identifier that no
    // onboarding check
    // needs, and every field staffing adds to Engagement later, silently,
    // because the
    // contract is the entity itself.
    [Obsolete(
        (
            "Rejected wide contract. Use GetEngagementRequirements, "
            + "which returns a bounded snapshot."
        ),
        error: true
    )]
    private static AIFunction CreateRejectedWideEngagementLookup(IEngagementRepository engagements) =>
        AIFunctionFactory.Create((string engagementId,
            CancellationToken cancellationToken) =>
                engagements.FindAsync(engagementId,
                    cancellationToken),
            name: "GetEngagement",
            description: "Returns the engagement record with the given identifier.");
}
