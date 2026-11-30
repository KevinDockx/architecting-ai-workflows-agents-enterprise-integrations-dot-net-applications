using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Coordination;

/// <summary>
/// The agent-assisted case preparation, as the application sees it. The
/// application decides
/// what the coordinator may see, who it acts as, and what happens to whatever
/// it hands back.
/// Which agent framework and which model sit behind this lives in the
/// infrastructure project.
/// </summary>
public interface ICasePreparationCoordinator
{
    /// <summary>The model the agents run on. Recorded on the run and on every
    /// value the run proposes.</summary>
    string ModelId { get; }

    /// <summary>Whether the instructions carry the guardrail guidance. The
    /// application boundary holds either way.</summary>
    bool IncludesGuardrailInstructions { get; }

    /// <summary>
    /// Runs the coordinator to the end and returns its review package. It
    /// writes nothing to the
    /// case except evidence through <paramref name="log"/>. Cancelling the
    /// token stops the run.
    /// </summary>
    Task<CoordinatorResult> PrepareAsync(CoordinatorRequest request,
        ICoordinatorRunLog log,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Everything a run is given. The coordinator sees <see cref="Brief"/>. Each
/// document in
/// <see cref="Documents"/> goes to the document specialist on its own, and only
/// when the
/// coordinator hands it over.
/// </summary>
public sealed record CoordinatorRequest(Guid CaseId,
    CaseBrief Brief,
    IReadOnlyList<DocumentBrief> Documents,
    Caller Coordinator,
    Caller DocumentSpecialist);

/// <summary>
/// The coordinator's whole view of the case: the submitted values it must not
/// change, the
/// documents that are attached, and what has already been proposed. No document
/// text, no
/// engagement record, no history, no approvals.
/// </summary>
public sealed record CaseBrief(string Reference,
    OnboardingStatus Status,
    string SubmittedRole,
    decimal SubmittedDailyRate,
    DateOnly SubmittedStartDate,
    DateOnly SubmittedEndDate,
    IReadOnlyList<AttachedDocument> Documents,
    IReadOnlyList<ExistingProposal> ExistingProposals);

public sealed record AttachedDocument(DocumentType DocumentType,
    string FileName);

public sealed record ExistingProposal(DocumentType DocumentType,
    CandidateFactType Field,
    string Value);

/// <summary>One document, on its own, for the document specialist.</summary>
public sealed record DocumentBrief(DocumentType DocumentType,
    string FileName,
    string Text);

/// <summary>The package, or the reason there is none.</summary>
public sealed record CoordinatorResult(ReviewPackage? Package,
    string? Problem)
{
    public static CoordinatorResult Delivered(ReviewPackage package) => new(package,
        null);

    public static CoordinatorResult NotDelivered(string problem) => new(null,
        problem);
}

/// <summary>
/// Where a run records its evidence while it happens: each capability an agent
/// selects, each
/// specialist handoff, and each call to something that was never registered.
/// Evidence only;
/// nothing here changes the case.
/// </summary>
public interface ICoordinatorRunLog
{
    Task SelectedAsync(string agent,
        string capability,
        CapabilityOutcome outcome,
        string detail,
        CancellationToken cancellationToken);

    Task HandedOffAsync(SpecialistResult result,
        CancellationToken cancellationToken);

    /// <summary>Records a call to a function the agent was never given. It was
    /// not run.</summary>
    Task RefusedAsync(Caller caller,
        string agent,
        string functionName,
        CancellationToken cancellationToken);
}
