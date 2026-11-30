using System.ComponentModel;
using Microsoft.Extensions.AI;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Infrastructure.Coordination;

/// <summary>
/// The tools each agent is given, and nothing else. Every tool is bound to the
/// case in hand, so
/// an agent cannot point one at another case. The coordinator gets the two
/// reads and the
/// handoff. The document specialist gets the analysis of its one document.
/// Neither gets a tool
/// that writes: what they propose comes back as a package, and the application
/// writes it.
/// </summary>
internal static class CasePreparationTools
{
    public const string HandOffToDocumentSpecialist = nameof(HandOffToDocumentSpecialist);

    public static IReadOnlyList<AIFunction> ForCoordinator(Guid caseId,
        IOnboardingCapabilities capabilities,
        ICoordinatorRunLog log,
        Func<DocumentType, CancellationToken, Task<SpecialistResult>> handOff)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(handOff);

        return
        [
            AIFunctionFactory.Create(async (CancellationToken cancellationToken) =>
                {
                    var result = await capabilities
                        .GetEngagementRequirementsAsync(caseId,
                            cancellationToken);
                    await LogAsync(log,
                        CasePreparationPolicy.CoordinatorAgent,
                        CapabilityNames.GetEngagementRequirements,
                        result,
                        (
                            "Read the allowed role, maximum rate, end "
                            + "date and owner of the engagement."
                        ),
                        cancellationToken);
                    return result;
                },
                name: CapabilityNames.GetEngagementRequirements,
                description: (
                    "Returns what the engagement on this case allows: "
                    + "the allowed role, the maximum daily rate, "
                ) +
                             (
                                 "the engagement end date and the "
                                 + "engagement owner. Reads only."
                             )),

            AIFunctionFactory.Create(async (CancellationToken cancellationToken) =>
                {
                    var result = await capabilities.FindExistingContractorAsync(caseId,
                        cancellationToken);
                    await LogAsync(log,
                        CasePreparationPolicy.CoordinatorAgent,
                        CapabilityNames.FindExistingContractor,
                        result,
                        result.Value is { AlreadyRegistered: true } check
                            ? $"Already registered as " +
                                $"{string.Join(", ", check.Matches.Select(match => match.ContractorId))}."
                            : (
                                "No registered contractor matches this "
                                + "subcontractor."
                            ),
                        cancellationToken);
                    return result;
                },
                name: CapabilityNames.FindExistingContractor,
                description: (
                    "Checks whether the subcontractor on this case is "
                    + "already in the contractor registry. Reads only."
                )),

            AIFunctionFactory.Create(([Description(
                    "The supporting document to hand over."
                )] DocumentType documentType,
                CancellationToken cancellationToken) => handOff(documentType,
                    cancellationToken),
                name: HandOffToDocumentSpecialist,
                description: (
                    "Hands one supporting document on this case to the "
                    + "document specialist, who analyses that "
                ) +
                             (
                                 "document alone and returns the values "
                                 + "it states and short observations. One "
                                 + "document per call."
                             ))
        ];
    }

    public static IReadOnlyList<AIFunction> ForDocumentSpecialist(Guid caseId,
        DocumentType documentType,
        IOnboardingCapabilities capabilities,
        ICoordinatorRunLog log,
        Action<CapabilityResult<AnalyzedDocument>> analysed)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(analysed);

        return
        [
            AIFunctionFactory.Create(async (CancellationToken cancellationToken) =>
                {
                    var result = await capabilities
                        .AnalyzeSupportingDocumentAsync(caseId,
                            documentType,
                            cancellationToken);
                    analysed(result);
                    await LogAsync(log,
                        CasePreparationPolicy.DocumentSpecialistAgent,
                        CapabilityNames.AnalyzeSupportingDocument,
                        result,
                        $"Analysed the {documentType}: {result.Value?.ProposedValues.Count ?? 0} " +
                            $"value(s) proposed, nothing recorded.",
                        cancellationToken);
                    return result;
                },
                name: CapabilityNames.AnalyzeSupportingDocument,
                description: (
                    $"Analyses the {documentType} you were given and "
                    + "returns the values it states, validated by "
                    + "the application. Records nothing."
                ))
        ];
    }

    private static Task LogAsync<T>(ICoordinatorRunLog log,
        string agent,
        string capability,
        CapabilityResult<T> result,
        string completedDetail,
        CancellationToken cancellationToken)
        where T : class =>
        log.SelectedAsync(agent,
            capability,
            result.Outcome,
            result.Outcome == CapabilityOutcome.Completed ? completedDetail
                : result.Reason ?? result.Outcome.ToString(),
            cancellationToken);
}
