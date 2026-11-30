using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;
using NorthglassOnboarding.Application.Recovery;

namespace NorthglassOnboarding.Web.Pages.Cases;

// The review screen. Submitted values and candidate facts are shown side by
// side and
// are never merged, because the reviewer has to be able to tell at a glance
// which
// values a person entered and which ones a model proposed.
public class DetailsModel(OnboardingCaseService onboarding,
    ICapabilitySurface capabilities,
    ICallerContext callerContext,
    CaseRecoveryService recovery,
    CasePreparationService casePreparation) : PageModel
{
    public OnboardingCase Case { get; private set; } = default!;

    public Engagement? Engagement { get; private set; }

    public IReadOnlyList<CandidateFactRow>
        CandidateFactRows { get; private set; } = [];

    public IReadOnlyList<CandidateFact>
        ObservedInconsistencies { get; private set; } = [];

    public IReadOnlyList<CapabilityRow> CapabilityRows { get; private set; } =
        [];

    /// <summary>The work this case published to the outbox.</summary>
    public IReadOnlyList<OutboxMessage> OutboxMessages { get; private set; } =
        [];

    /// <summary>Everything the case recorded, oldest first.</summary>
    public IReadOnlyList<CaseHistoryEntry> History { get; private set; } = [];

    /// <summary>What the recovery action on the previous request did.</summary>
    [TempData]
    public string? RecoveryResult { get; set; }

    [TempData]
    public bool RecoverySucceeded { get; set; }

    /// <summary>What starting or cancelling the coordinator on the previous
    /// request did.</summary>
    [TempData]
    public string? CoordinatorMessage { get; set; }

    [TempData]
    public bool CoordinatorSucceeded { get; set; }

    /// <summary>Who called which capability on the previous request.</summary>
    [TempData]
    public string? CapabilityCall { get; set; }

    /// <summary>The JSON the capability returned, exactly as a model would
    /// receive it.</summary>
    [TempData]
    public string? CapabilityResult { get; set; }

    [BindProperty]
    [StringLength(
        2000
    )]
    [Display(
        Name = "Notes"
    )]
    public string? Notes { get; set; }

    /// <summary>Who every action on this page runs as. It comes from the caller
    /// context, never from the form.</summary>
    public Caller? ActingAs => callerContext.Current;

    public static IReadOnlyList<ReviewRule> ReviewRules => ReviewPolicy.Rules;

    public IReadOnlyList<SupportingDocument> OrderedDocuments =>
        [.. Case.Documents.OrderBy(document => document.DocumentType)];

    public IReadOnlyList<CaseException> OrderedExceptions =>
        [.. Case.Exceptions
            .OrderBy(caseException => caseException.IsResolved)
            .ThenByDescending(caseException => caseException.Severity)
            .ThenBy(caseException => caseException.RuleId)];

    public int OpenBlockingCount => Case.Exceptions.Count(caseException => caseException.IsOpenAndBlocking);

    public IReadOnlyList<CaseApproval> OrderedApprovals =>
        [.. Case.Approvals.OrderByDescending(approval => approval.RequestedForVersion)
            .ThenBy(approval => approval.DecisionType)];

    public IReadOnlyList<AnalysisRun> OrderedAnalysisRuns =>
        [.. Case.AnalysisRuns.OrderBy(run => run.RecordedAt).ThenBy(run => run.ResultId)];

    public IReadOnlyList<CapabilityAttempt> OrderedCapabilityAttempts =>
        [.. Case.CapabilityAttempts.OrderByDescending(attempt => attempt.AttemptedAt)];

    public IReadOnlyList<HandoffAttempt> OrderedHandoffAttempts =>
        [.. Case.HandoffAttempts.OrderBy(attempt => attempt.AttemptedAt).ThenBy(attempt => attempt
            .Attempt)];

    public bool HasHandoff =>
        Case.ContractorReference is not null || OutboxMessages.Count > 0 || Case
            .HandoffAttempts.Count > 0;

    public bool IsProvisioning => Case.Status == OnboardingStatus.Provisioning;

    public bool NeedsAttention => Case.Status == OnboardingStatus
        .NeedsAttention;

    /// <summary>The open exception that explains why the case needs
    /// attention.</summary>
    public CaseException? AttentionException =>
        Case.Exceptions
            .Where(caseException => !caseException.IsResolved && caseException
                    .RuleId == Case.AttentionReason switch
            {
                AttentionReason.AnalysisUnavailable => OnboardingCase
                    .AnalysisUnavailableRuleId,
                AttentionReason.HandoffFailed => OnboardingCase
                    .ContractorHandoffFailedRuleId,
                AttentionReason.ApprovalExpired => OnboardingCase
                    .ApprovalExpiredRuleId,
                _ => null
            })
            .MaxBy(caseException => caseException.DetectedAt);

    /// <summary>The recovery actions that fit why this case stopped. Reject
    /// always fits.</summary>
    public IReadOnlyList<RecoveryRule> RecoveryRules =>
        [.. RecoveryPolicy.Rules.Where(rule => rule.RequiredReason is null || rule.RequiredReason == Case
                .AttentionReason)];

    /// <summary>Whether the person acting may start or cancel the coordinator.
    /// The service checks again.</summary>
    public bool MayRunCoordinator => CasePreparationPolicy.MayStart(ActingAs);

    /// <summary>The most recent coordinator run, finished or not.</summary>
    public CoordinatorRun? LatestCoordinatorRun => Case.CoordinatorRuns.MaxBy(run => run.StartedAt);

    public IReadOnlyList<CoordinatorRun> EarlierCoordinatorRuns =>
        [.. Case.CoordinatorRuns.Where(run => run != LatestCoordinatorRun).OrderByDescending(run => run
            .StartedAt)];

    public bool CanPrepareWithCoordinator =>
        Case.Status == CasePreparationPolicy.StartingStatus && Case
            .ActiveCoordinatorRun is null;

    public static IReadOnlyList<DocumentType> AnalysableDocumentTypes =>
        [DocumentType.StatementOfWork, DocumentType.InsuranceCertificate,
            DocumentType.SkillsProfile];

    public bool IsAnalyzing => Case.Status == OnboardingStatus.Analyzing;

    public bool CanRunAnalysis => Case.Status
        is OnboardingStatus.Submitted
        or OnboardingStatus.NeedsReview
        || (Case.Status == OnboardingStatus.NeedsAttention && Case
            .AttentionReason == AttentionReason.AnalysisUnavailable);

    public bool CanBeginReview => Case.Status == OnboardingStatus.Submitted;

    public bool CanDecide => Case.Status == OnboardingStatus.NeedsReview;

    // A case in NeedsAttention is rejected through a recorded recovery action
    // instead.
    public bool CanReject => Case.Status
        is OnboardingStatus.Submitted
        or OnboardingStatus.NeedsReview;

    public bool CanResolve(CaseException caseException) =>
        CanDecide && !caseException.IsResolved && ExceptionRouting.RouteFor(caseException.RuleId).Waivable;

    public static string RecoveryLabel(RecoveryActionType action) => action switch
    {
        RecoveryActionType.ReviewManually => "Review manually",
        RecoveryActionType.RetryHandoff => "Retry handoff",
        RecoveryActionType.RequestApprovalAgain => "Request approval again",
        _ => "Reject the case"
    };

    public string DocumentLabel(Guid documentId)
    {
        var document = Case.Documents.FirstOrDefault(candidate => candidate.Id == documentId);
        return document is null ? "unknown document" : DocumentTypeNames
            .Display(document.DocumentType);
    }

    public async Task<IActionResult> OnGetAsync(Guid id,
        CancellationToken cancellationToken) =>
        await LoadAsync(id,
            cancellationToken) ? Page() : NotFound();

    public Task<IActionResult> OnPostRunAnalysisAsync(Guid id,
        CancellationToken cancellationToken) =>
        // The request only queues the work. The background service does the
        // analysis.
        DecideAsync(id,
            () => onboarding.QueueForAnalysisAsync(id,
                cancellationToken),
            cancellationToken);

    // None of the review handlers takes a reviewer: the services act as the
    // caller context's caller.
    public Task<IActionResult> OnPostBeginReviewAsync(Guid id,
        CancellationToken cancellationToken) =>
        DecideAsync(id,
            () => onboarding.BeginReviewAsync(id,
                cancellationToken),
            cancellationToken);

    public Task<IActionResult> OnPostAcceptAsync(Guid id,
        CancellationToken cancellationToken) =>
        DecideAsync(id,
            () => onboarding.AcceptAsync(id,
                Notes,
                cancellationToken),
            cancellationToken);

    public Task<IActionResult> OnPostRejectAsync(Guid id,
        CancellationToken cancellationToken) =>
        DecideAsync(id,
            () => onboarding.RejectAsync(id,
                Notes,
                cancellationToken),
            cancellationToken);

    public Task<IActionResult> OnPostResolveExceptionAsync(Guid id,
        Guid exceptionId,
        string? resolution,
        CancellationToken cancellationToken) =>
        DecideAsync(id,
            () => onboarding.ResolveExceptionAsync(id,
                exceptionId,
                resolution ?? string.Empty,
                cancellationToken),
            cancellationToken);

    /// <summary>
    /// Takes one recovery action as the caller the host identified. The
    /// recovery policy decides
    /// whether they may, and the case records the attempt either way.
    /// </summary>
    public Task<IActionResult> OnPostRecoverAsync(Guid id,
        RecoveryActionType recoveryAction,
        string? recoveryReason,
        CancellationToken cancellationToken)
    {
        var reason = recoveryReason ?? string.Empty;

        return DecideAsync(id,
            async () =>
        {
            var result = recoveryAction switch
            {
                RecoveryActionType.ReviewManually => await recovery
                    .ReviewManuallyAsync(id,
                        reason,
                        cancellationToken),
                RecoveryActionType.RetryHandoff => await recovery
                    .RetryHandoffAsync(id,
                        reason,
                        cancellationToken),
                RecoveryActionType.RequestApprovalAgain => await recovery
                    .RequestApprovalAgainAsync(id,
                        reason,
                        cancellationToken),
                _ => await recovery.RejectAsync(id,
                    reason,
                    cancellationToken)
            };

            RecoverySucceeded = result.Outcome == RecoveryOutcome.Completed;
            RecoveryResult = $"{ActingAs?.Name ?? "An unidentified caller"}: " +
                $"{RecoveryLabel(recoveryAction)} " +
                $"{result.Outcome.ToString().ToLowerInvariant()}. {result.Detail}";
        },
            cancellationToken);
    }

    /// <summary>
    /// Starts the case-preparation coordinator as the caller the host
    /// identified. The request only
    /// records the run; the background service executes it. Without Foundry
    /// settings the run fails
    /// at once, with the same message analysis gives, and the case is
    /// unchanged.
    /// </summary>
    public Task<IActionResult> OnPostPrepareWithCoordinatorAsync(Guid id,
        CancellationToken cancellationToken) =>
        DecideAsync(id,
            async () =>
        {
            var run = await casePreparation.StartAsync(id,
                cancellationToken);

            CoordinatorSucceeded = run.Status == CoordinatorRunStatus.Running;
            CoordinatorMessage = CoordinatorSucceeded
                ? $"{run.StartedBy} started the case-preparation coordinator. It runs in the " +
                    $"background; refresh to follow it."
                : $"The coordinator could not start. {run.Outcome}";
        },
            cancellationToken);

    /// <summary>Cancels a running coordinator as the caller the host
    /// identified. Nothing it prepared is applied.</summary>
    public Task<IActionResult> OnPostCancelCoordinatorRunAsync(Guid id,
        Guid runId,
        CancellationToken cancellationToken) =>
        DecideAsync(id,
            async () =>
        {
            await casePreparation.CancelAsync(id,
                runId,
                cancellationToken);

            CoordinatorSucceeded = true;
            CoordinatorMessage =
                $"{ActingAs?.Name} cancelled the coordinator run. Nothing it prepared will be applied.";
        },
            cancellationToken);

    /// <summary>
    /// Calls one capability through the same surface a model uses, as the
    /// caller the host
    /// identified. Every field on the form is sent as an argument; a capability
    /// binds only the
    /// ones it declares, just as it would ignore anything extra a model sent.
    /// </summary>
    public async Task<IActionResult> OnPostInvokeCapabilityAsync(Guid id,
        string capability,
        DocumentType documentType,
        CandidateFactType field,
        string? value,
        string? reason,
        CancellationToken cancellationToken)
    {
        var arguments = new Dictionary<string, string>
        {
            [
                "caseId"
            ] = id.ToString(),
            [
                "documentType"
            ] = documentType.ToString(),
            [
                "field"
            ] = field.ToString(),
            [
                "value"
            ] = value ?? string.Empty,
            [
                "reason"
            ] = reason ?? string.Empty
        };

        CapabilityCall = $"{ActingAs?.Name ?? "An unidentified caller"} called {capability}";

        try
        {
            CapabilityResult = await capabilities.InvokeAsync(capability,
                arguments,
                cancellationToken);
        }
        catch (KeyNotFoundException exception)
        {
            CapabilityResult = exception.Message;
        }

        return RedirectToPage("/Cases/Details",
            new { id });
    }

    private async Task<IActionResult> DecideAsync(Guid id,
        Func<Task> decision,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return await LoadAsync(id,
                cancellationToken) ? Page() : NotFound();
        }

        try
        {
            await decision();
        }
        catch (Exception exception) when (exception
            is InvalidOnboardingTransitionException
            or DecisionRefusedException
            or ConcurrentCaseUpdateException
            or ArgumentException)
        {
            // Refused transitions, refused decisions, missing reasons and
            // decisions made on a case
            // someone else changed in the meantime are shown, not thrown. A
            // refused decision has
            // already been recorded on the case; a conflicting one saved
            // nothing.
            ModelState.AddModelError(string.Empty,
                exception.Message);
            return await LoadAsync(id,
                cancellationToken) ? Page() : NotFound();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }

        return RedirectToPage("/Cases/Details",
            new { id });
    }

    private async Task<bool> LoadAsync(Guid id,
        CancellationToken cancellationToken)
    {
        var onboardingCase = await onboarding.FindCaseAsync(id,
            cancellationToken);
        if (onboardingCase is null)
        {
            return false;
        }

        Case = onboardingCase;
        Engagement = await onboarding.FindEngagementAsync(onboardingCase.EngagementId,
            cancellationToken);
        OutboxMessages = await onboarding.ListOutboxMessagesAsync(onboardingCase.Id,
            cancellationToken);
        History = CaseHistory.For(onboardingCase,
            DocumentLabel);

        ObservedInconsistencies =
            [.. onboardingCase.CandidateFacts
                .Where(fact => fact.FactType == CandidateFactType
                        .ObservedInconsistency)
                .OrderBy(fact => fact.ProposedAt)];

        CandidateFactRows =
            [.. onboardingCase.CandidateFacts
                .Where(fact => fact.FactType != CandidateFactType
                        .ObservedInconsistency)
                .OrderBy(fact => DocumentLabel(fact.SupportingDocumentId))
                .ThenBy(fact => fact.FactType)
                .Select(ToRow)];

        CapabilityRows =
            [.. capabilities.Capabilities.Select(description => new CapabilityRow(description.Name,
                description.Description,
                CapabilityPolicy.RuleFor(description.Name),
                onboardingCase.CapabilityAttempts
                .Where(attempt => attempt.Capability == description.Name)
                .MaxBy(attempt => attempt.AttemptedAt)))];

        return true;
    }

    private CandidateFactRow ToRow(CandidateFact fact)
    {
        var submitted = SubmittedValueFor(fact);

        return new CandidateFactRow(fact,
            DocumentLabel(fact.SupportingDocumentId),
            submitted,
            submitted is null ? null : string.Equals(submitted,
                fact.Value,
                StringComparison.OrdinalIgnoreCase));
    }

    private string? SubmittedValueFor(CandidateFact fact) => fact.FactType switch
    {
        CandidateFactType.DailyRate => Case.AgreedRate.ToString("0.##",
            CultureInfo.InvariantCulture),
        CandidateFactType.StartDate => Case.StartDate.ToString("yyyy-MM-dd",
            CultureInfo.InvariantCulture),
        CandidateFactType.EndDate => Case.EndDate.ToString("yyyy-MM-dd",
            CultureInfo.InvariantCulture),
        CandidateFactType.StatedRole => Case.ProposedRole,
        CandidateFactType.DetectedDocumentType => Case.Documents
            .FirstOrDefault(document => document.Id == fact.SupportingDocumentId)?
            .DocumentType.ToString(),
        _ => null
    };
}

/// <summary>One proposed value, next to the submitted value it can be compared
/// with.</summary>
public sealed record CandidateFactRow(CandidateFact Fact,
    string DocumentLabel,
    string? SubmittedValue,
    bool? Matches);

/// <summary>One capability on the surface, the rule that governs it, and the
/// last time it was called here.</summary>
public sealed record CapabilityRow(string Name,
    string Description,
    CapabilityRule? Rule,
    CapabilityAttempt? LastAttempt);
