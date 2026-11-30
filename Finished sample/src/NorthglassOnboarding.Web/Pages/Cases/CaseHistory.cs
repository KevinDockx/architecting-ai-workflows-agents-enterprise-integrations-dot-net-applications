using System.Globalization;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Web.Pages.Cases;

/// <summary>
/// Everything the case has recorded, in one chronological list: what the model
/// proposed,
/// what the rules found, who decided what, every approval request and callback,
/// reminders,
/// escalations, handoff attempts, recovery actions, refused capability calls
/// and review decisions, and coordinator
/// runs with their specialist handoffs. Nothing here is new data; it is the
/// evidence the case already keeps, read in the order it happened. The agents'
/// conversations
/// are not part of it, because they were never kept.
/// </summary>
public static class CaseHistory
{
    public static IReadOnlyList<CaseHistoryEntry> For(OnboardingCase onboardingCase,
        Func<Guid, string> documentLabel)
    {
        ArgumentNullException.ThrowIfNull(onboardingCase);
        ArgumentNullException.ThrowIfNull(documentLabel);

        var entries = new List<CaseHistoryEntry>
        {
            new(onboardingCase.CreatedAt,
                "submitted",
                "text-bg-secondary",
                onboardingCase.CreatedBy,
                $"Submitted {onboardingCase.SubcontractorFullName} at a daily rate of " +
                    $"{Rate(onboardingCase.AgreedRate)}.")
        };

        entries.AddRange(onboardingCase.AnalysisRuns.Select(run => new CaseHistoryEntry(run.RecordedAt,
            "model result",
            "text-bg-secondary",
            run.ModelId,
            $"{documentLabel(run.SupportingDocumentId)}: {run.Outcome.ToString().ToLowerInvariant()} " +
    $"(produced for version {run.ProducedForVersion}). {run.Detail}")));

        entries.AddRange(onboardingCase.CandidateFacts.Select(fact => new CaseHistoryEntry(fact.ProposedAt,
            "proposal",
            "text-bg-warning",
            fact.ProposedBy,
            $"{CandidateFactNames.Display(fact.FactType)} = {fact.Value}, from the " +
                $"{documentLabel(fact.SupportingDocumentId).ToLowerInvariant()} " +
    $"({(fact.Source == CandidateFactSource.ModelAnalysis ? "model analysis" : "capability call")}). " +
        $"Not applied.")));

        foreach (var caseException in onboardingCase.Exceptions)
        {
            var conflict = caseException.SubmittedValue is null
                ? string.Empty
                : $" Submitted {caseException.SubmittedValue}; found {caseException.FoundValue} in " +
                    $"{caseException.FoundIn}.";

            entries.Add(new CaseHistoryEntry(caseException.DetectedAt,
                "rule finding",
                "text-bg-danger",
                "rules",
                $"{caseException.RuleId} ({caseException.Severity.ToString().ToLowerInvariant()}, " +
                    $"routed to the " +
            $"{CallerRoleNames.Display(caseException.OwnerRole)}): {caseException.Description}{conflict}"));

            if (caseException.ResolvedAt is { } resolvedAt)
            {
                entries.Add(new CaseHistoryEntry(resolvedAt,
                    "exception resolved",
                    "text-bg-success",
                    caseException.ResolvedBy!,
                    $"{caseException.RuleId}: {caseException.Resolution}"));
            }
        }

        entries.AddRange(onboardingCase.Decisions.Select(decision => new CaseHistoryEntry(decision
            .DecidedAt,
            decision.DecisionType == DecisionType.Review ? "review"
        : "approval",
            decision.Outcome switch
    {
        DecisionOutcome.Accepted => "text-bg-success",
        DecisionOutcome.Rejected => "text-bg-danger",
        _ => "text-bg-light"
    },
            decision.DecidedBy,
            $"{Decision(decision.DecisionType)} {decision.Outcome.ToString().ToLowerInvariant()}." +
    (string.IsNullOrWhiteSpace(decision.Notes) ? string.Empty : $" {decision.Notes}"))));

        entries.AddRange(onboardingCase.Approvals.Select(approval => new CaseHistoryEntry(
            approval.RequestedAt,
            "approval requested",
            "text-bg-primary",
            "approval platform",
            $"{Decision(approval.DecisionType)} {approval.ExternalReference} requested from " +
                $"{approval.ApproverName} " +
    $"for version {approval.RequestedForVersion}. Reminder {Time(approval.RemindAt)}, escalation " +
        $"{Time(approval.EscalateAt)}, " +
    $"expiry {Time(approval.ExpiresAt)}.")));

        entries.AddRange(onboardingCase.ApprovalCallbacks.Select(callback => new CaseHistoryEntry(
            callback.ReceivedAt,
            $"callback {Callback(callback.Outcome)}",
            callback.Outcome switch
    {
        ApprovalCallbackOutcome.Applied => "text-bg-success",
        ApprovalCallbackOutcome.Duplicate => "text-bg-secondary",
        _ => "text-bg-danger"
    },
            callback.DecidedBy,
            $"{callback.ExternalReference} reported " +
                $"{callback.ReportedOutcome.ToString().ToLowerInvariant()} " +
    $"(case at version {callback.CaseVersion}). {callback.Detail}")));

        entries.AddRange(onboardingCase.ApprovalFollowUps.Select(followUp => new CaseHistoryEntry(
            followUp.RecordedAt,
            followUp.Kind.ToString().ToLowerInvariant(),
            followUp.Kind == ApprovalFollowUpKind.Reminder
                ? "text-bg-info"
        : "text-bg-warning",
            followUp.Recipient,
            followUp.Detail)));

        entries.AddRange(onboardingCase.HandoffAttempts.Select(attempt => new CaseHistoryEntry(
            attempt.AttemptedAt,
            "handoff",
            attempt.Outcome is HandoffOutcome.Created or HandoffOutcome
        .Reconciled ? "text-bg-success" : "text-bg-warning",
            "contractor registry",
            $"Attempt {attempt.Attempt}, {attempt.Outcome.ToString().ToLowerInvariant()}, key " +
                $"{attempt.IdempotencyKey}. {attempt.Detail}")));

        entries.AddRange(onboardingCase.RecoveryActions.Select(action => new CaseHistoryEntry(
            action.RecordedAt,
            $"recovery {action.Outcome.ToString().ToLowerInvariant()}",
            action.Outcome == RecoveryOutcome.Completed ? "text-bg-dark"
        : "text-bg-danger",
            action.ActorName,
            $"{action.Action} for {action.AttentionReason?.ToString() ?? "no attention reason"}. " +
                $"Reason: {action.Reason} Result: {action.Detail}")));

        // Refusals are evidence too: who tried which capability or review
        // decision, and why the application said no.
        entries.AddRange(onboardingCase.CapabilityAttempts
            .Where(attempt => attempt.Outcome == CapabilityOutcome.Rejected)
            .Select(attempt => new CaseHistoryEntry(attempt.AttemptedAt,
                ReviewPolicy.RuleFor(attempt.Capability) is null ? "capability refused" : "review refused",
                "text-bg-danger",
                attempt.CallerName,
                $"{attempt.Capability} (role: {CallerRoleName(attempt.CallerRole)}): {attempt.Detail}")));

        foreach (var run in onboardingCase.CoordinatorRuns)
        {
            entries.Add(new CaseHistoryEntry(run.StartedAt,
                "coordinator started",
                "text-bg-info",
                run.StartedBy,
                $"Started the case-preparation coordinator for version {run.StartedForVersion}, acting " +
                    $"as {run.ActingAs}" +
            (run.GuardrailInstructions is { } guardrails
                ? $", guardrail instructions {(guardrails ? "included" : "switched off")}." : ".")));

            entries.AddRange(run.Handoffs.Select(handoff => new CaseHistoryEntry(handoff.At,
                "specialist handoff",
                "text-bg-info",
                CasePreparationPolicy.DocumentSpecialistAgent,
                $"{DocumentTypeNames.Display(handoff.DocumentType)} ({handoff.Result.FileName}): " +
        (handoff.Result.Analysed
            ? string.Join(", ",
                handoff.Result.Values.Select(value => $"{CandidateFactNames.Display(value.FactType)} = " +
                    $"{value.Value}"))
            : handoff.Result.Detail) +
        (handoff.Result.Observations.Count == 0 ? string.Empty
            : $". Observations: {string.Join(" ", handoff.Result.Observations)}"))));

            if (run.FinishedAt is { } finishedAt)
            {
                entries.Add(new CaseHistoryEntry(finishedAt,
                    $"coordinator {run.Status.ToString().ToLowerInvariant()}",
                    run.Status == CoordinatorRunStatus.Completed
                    ? "text-bg-success" : "text-bg-danger",
                    run.ActingAs,
                    run.Outcome ?? run.Status.ToString()));
            }
        }

        return [.. entries.OrderBy(entry => entry.At)];
    }

    private static string Decision(DecisionType decisionType) => decisionType switch
    {
        DecisionType.EngagementApproval => "Engagement approval",
        DecisionType.FinanceApproval => "Finance approval",
        _ => "Review"
    };

    private static string Callback(ApprovalCallbackOutcome outcome) => outcome switch
    {
        ApprovalCallbackOutcome.Applied => "applied",
        ApprovalCallbackOutcome.Duplicate => "ignored as duplicate",
        ApprovalCallbackOutcome.Stale => "rejected as stale",
        _ => "refused"
    };

    private static string Rate(decimal rate) => rate.ToString("0.##",
        CultureInfo.InvariantCulture);

    private static string CallerRoleName(CallerRole? role) => role is { } known ? CallerRoleNames
        .Display(known) : "no role";

    private static string Time(DateTimeOffset at) => at.ToString("yyyy-MM-dd HH:mm:ss",
        CultureInfo.InvariantCulture);
}

/// <summary>One line of the case history.</summary>
public sealed record CaseHistoryEntry(DateTimeOffset At,
    string Kind,
    string Badge,
    string Who,
    string What);
