using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Coordination;

namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// One run of the case-preparation coordinator: who started it, what it
/// selected, what its
/// specialists handed back, the review package it proposed, and what the
/// application did with
/// it. A run is evidence, like the analysis log, so it never moves the case
/// version. The
/// conversation the agents had is working memory and is not kept here.
/// </summary>
public sealed class CoordinatorRun
{
    private const int MaximumOutcomeLength = 2000;

    private readonly List<CoordinatorStep> _steps = [];
    private readonly List<SpecialistHandoff> _handoffs = [];

    private CoordinatorRun()
    {
    }

    internal CoordinatorRun(Guid onboardingCaseId,
        string startedBy,
        string actingAs,
        bool? guardrailInstructions,
        string? modelId,
        DateTimeOffset startedAt,
        int startedForVersion)
    {
        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        StartedBy = Guard.NotBlank(startedBy);
        ActingAs = Guard.NotBlank(actingAs);
        GuardrailInstructions = guardrailInstructions;
        ModelId = modelId is null ? null : Guard.NotBlank(modelId);
        StartedAt = startedAt;
        StartedForVersion = startedForVersion;
        Status = CoordinatorRunStatus.Running;
    }

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    /// <summary>The operations reviewer who started the run. The coordinator
    /// acts for them.</summary>
    public string StartedBy { get; private set; } = string.Empty;

    /// <summary>The identity the coordinator acts under, which names the
    /// reviewer as well.</summary>
    public string ActingAs { get; private set; } = string.Empty;

    /// <summary>Whether the coordinator's instructions carried the guardrail
    /// guidance. Null when the run never reached a model.</summary>
    public bool? GuardrailInstructions { get; private set; }

    /// <summary>The model the agents ran on. Null when the run never reached a
    /// model.</summary>
    public string? ModelId { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>The case version the run prepared a package for. A package for
    /// any other version is not applied.</summary>
    public int StartedForVersion { get; private set; }

    public CoordinatorRunStatus Status { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    /// <summary>What the application did, in a sentence or two.</summary>
    public string? Outcome { get; private set; }

    public string? CancellationRequestedBy { get; private set; }

    public DateTimeOffset? CancellationRequestedAt { get; private set; }

    /// <summary>The review package the coordinator handed back, whether or not
    /// it was applied.</summary>
    public ReviewPackage? Package { get; private set; }

    /// <summary>Every capability the agents selected, in order, including the
    /// ones that were refused.</summary>
    public IReadOnlyList<CoordinatorStep> Steps => _steps;

    /// <summary>Every document handed to the document specialist, and the
    /// structured result that came back.</summary>
    public IReadOnlyList<SpecialistHandoff> Handoffs => _handoffs;

    internal CoordinatorStep AddStep(string agent,
        string capability,
        CapabilityOutcome outcome,
        string detail,
        DateTimeOffset at)
    {
        var step = new CoordinatorStep(Id,
            _steps.Count + 1,
            agent,
            capability,
            outcome,
            detail,
            at);
        _steps.Add(step);
        return step;
    }

    internal SpecialistHandoff AddHandoff(SpecialistResult result,
        DateTimeOffset at)
    {
        var handoff = new SpecialistHandoff(Id,
            _handoffs.Count + 1,
            result,
            at);
        _handoffs.Add(handoff);
        return handoff;
    }

    internal void RequestCancellation(string requestedBy,
        DateTimeOffset at)
    {
        if (Status != CoordinatorRunStatus.Running)
        {
            throw new DecisionRefusedException($"The coordinator run is {Status}, so there is nothing " +
                $"to cancel.");
        }

        CancellationRequestedBy = Guard.NotBlank(requestedBy);
        CancellationRequestedAt = at;
    }

    internal void Complete(ReviewPackage package,
        string outcome,
        DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(package);
        Package = package;
        Finish(CoordinatorRunStatus.Completed,
            outcome,
            at);
    }

    internal void Reject(ReviewPackage? package,
        string outcome,
        DateTimeOffset at)
    {
        Package = package;
        Finish(CoordinatorRunStatus.Rejected,
            outcome,
            at);
    }

    /// <summary>Stops the run before anything was applied. A package it handed
    /// back, if any, is kept as evidence.</summary>
    internal void Interrupt(string outcome,
        DateTimeOffset at,
        ReviewPackage? package = null)
    {
        Package = package;
        Finish(CoordinatorRunStatus.Interrupted,
            outcome,
            at);
    }

    internal void Fail(string outcome,
        DateTimeOffset at) => Finish(CoordinatorRunStatus.Failed,
            outcome,
            at);

    private void Finish(CoordinatorRunStatus status,
        string outcome,
        DateTimeOffset at)
    {
        if (Status != CoordinatorRunStatus.Running)
        {
            throw new InvalidOperationException($"Coordinator run {Id} has already finished as {Status}.");
        }

        var trimmed = Guard.NotBlank(outcome);
        Outcome = trimmed.Length <= MaximumOutcomeLength ? trimmed : trimmed[
            ..MaximumOutcomeLength
        ];
        Status = status;
        FinishedAt = at;
    }
}

/// <summary>Where a coordinator run stands.</summary>
public enum CoordinatorRunStatus
{
    /// <summary>Queued or in progress. Nothing has been applied.</summary>
    Running,

    /// <summary>The package passed validation and was applied in one
    /// transaction.</summary>
    Completed,

    /// <summary>The package failed validation, or could not be read, and
    /// nothing was applied.</summary>
    Rejected,

    /// <summary>
    /// The run was cancelled, the application stopped, or its outcome could not
    /// be saved because
    /// the case kept changing. Nothing was applied.
    /// </summary>
    Interrupted,

    /// <summary>The model could not be reached or is not configured. Nothing
    /// was applied.</summary>
    Failed
}
