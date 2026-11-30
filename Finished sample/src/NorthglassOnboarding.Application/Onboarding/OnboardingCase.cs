using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// The aggregate root. The onboarding application owns onboarding state, so
/// every status change goes through a method on this class and bumps
/// <see cref="Version"/>.
/// </summary>
public sealed class OnboardingCase
{
    /// <summary>Marks an exception that is about the analysis itself rather
    /// than about the case.</summary>
    public const string AnalysisUnavailableRuleId = "ANALYSIS-UNAVAILABLE";

    /// <summary>Marks an exception raised because the contractor handoff could
    /// not be completed.</summary>
    public const string ContractorHandoffFailedRuleId = "CONTRACTOR-HANDOFF";

    /// <summary>Marks an exception raised because a required approval was never
    /// answered.</summary>
    public const string ApprovalExpiredRuleId = "APPROVAL-EXPIRED";

    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss 'UTC'";

    private readonly List<SupportingDocument> _documents = [];
    private readonly List<ReviewDecision> _decisions = [];
    private readonly List<CandidateFact> _candidateFacts = [];
    private readonly List<CaseException> _exceptions = [];
    private readonly List<AnalysisRun> _analysisRuns = [];
    private readonly List<CapabilityAttempt> _capabilityAttempts = [];
    private readonly List<HandoffAttempt> _handoffAttempts = [];
    private readonly List<CaseApproval> _approvals = [];
    private readonly List<ApprovalCallbackRecord> _approvalCallbacks = [];
    private readonly List<ApprovalFollowUp> _approvalFollowUps = [];
    private readonly List<RecoveryAction> _recoveryActions = [];
    private readonly List<CoordinatorRun> _coordinatorRuns = [];

    private OnboardingCase()
    {
    }

    private OnboardingCase(string reference,
        SubmitOnboardingCaseRequest request,
        string requestedBy,
        DateTimeOffset submittedAt)
    {
        if (request.Documents.Count == 0)
        {
            throw new ArgumentException("An onboarding request needs at least one supporting document.",
                nameof(request));
        }

        if (request.EndDate < request.StartDate)
        {
            throw new ArgumentException("The end date cannot be earlier than the start date.",
                nameof(request));
        }

        Id = Guid.NewGuid();
        Reference = Guard.NotBlank(reference);
        SubcontractorFullName = Guard.NotBlank(request.SubcontractorFullName);
        SubcontractorCompanyName = Guard.NotBlank(request.SubcontractorCompanyName);
        SubcontractorEmail = Guard.NotBlank(request.SubcontractorEmail);
        EngagementId = Guard.NotBlank(request.EngagementId);
        ProposedRole = Guard.NotBlank(request.ProposedRole);
        AgreedRate = Guard.Positive(request.AgreedRate);
        StartDate = request.StartDate;
        EndDate = request.EndDate;
        Status = OnboardingStatus.Submitted;
        Version = 1;
        CreatedAt = submittedAt;
        CreatedBy = Guard.NotBlank(requestedBy);
        UpdatedAt = submittedAt;

        foreach (var document in request.Documents)
        {
            _documents.Add(new SupportingDocument(Id,
                document.FileName,
                document.DocumentType,
                document.TextContent,
                submittedAt));
        }
    }

    public Guid Id { get; private set; }

    public string Reference { get; private set; } = string.Empty;

    public string SubcontractorFullName { get; private set; } = string.Empty;

    public string SubcontractorCompanyName { get; private set; } = string.Empty;

    public string SubcontractorEmail { get; private set; } = string.Empty;

    public string EngagementId { get; private set; } = string.Empty;

    public string ProposedRole { get; private set; } = string.Empty;

    public decimal AgreedRate { get; private set; }

    public DateOnly StartDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    public OnboardingStatus Status { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// The contractor registry's reference for this subcontractor, once the
    /// registry has one.
    /// Finance owns the contractor record; the case only points at it.
    /// </summary>
    public string? ContractorReference { get; private set; }

    /// <summary>Why the case is in NeedsAttention. Null in every other
    /// status.</summary>
    public AttentionReason? AttentionReason { get; private set; }

    public IReadOnlyList<SupportingDocument> Documents => _documents;

    public IReadOnlyList<ReviewDecision> Decisions => _decisions;

    /// <summary>What the model proposed. Always beside the submitted values,
    /// never instead of them.</summary>
    public IReadOnlyList<CandidateFact> CandidateFacts => _candidateFacts;

    /// <summary>What the deterministic rules found.</summary>
    public IReadOnlyList<CaseException> Exceptions => _exceptions;

    /// <summary>Every analysis result this case has seen, applied or
    /// not.</summary>
    public IReadOnlyList<AnalysisRun> AnalysisRuns => _analysisRuns;

    /// <summary>Every call made against this case through the capability
    /// surface, allowed or refused.</summary>
    public IReadOnlyList<CapabilityAttempt> CapabilityAttempts =>
        _capabilityAttempts;

    /// <summary>Every attempt to hand the case to the contractor registry, and
    /// what came of it.</summary>
    public IReadOnlyList<HandoffAttempt> HandoffAttempts => _handoffAttempts;

    /// <summary>Every approval this case has requested, for any version, and
    /// where each one stands.</summary>
    public IReadOnlyList<CaseApproval> Approvals => _approvals;

    /// <summary>Every approval callback that reached this case, and what the
    /// case did with it.</summary>
    public IReadOnlyList<ApprovalCallbackRecord> ApprovalCallbacks =>
        _approvalCallbacks;

    /// <summary>Reminders, escalations and expiries of unanswered
    /// approvals.</summary>
    public IReadOnlyList<ApprovalFollowUp> ApprovalFollowUps =>
        _approvalFollowUps;

    /// <summary>Every recovery action taken or attempted on this
    /// case.</summary>
    public IReadOnlyList<RecoveryAction> RecoveryActions => _recoveryActions;

    /// <summary>Every run of the case-preparation coordinator, whatever came of
    /// it.</summary>
    public IReadOnlyList<CoordinatorRun> CoordinatorRuns => _coordinatorRuns;

    /// <summary>The coordinator run that has not finished yet, if there is
    /// one.</summary>
    public CoordinatorRun? ActiveCoordinatorRun =>
        _coordinatorRuns.FirstOrDefault(run => run.Status == CoordinatorRunStatus.Running);

    /// <summary>The approvals requested for the version the case is on
    /// now.</summary>
    public IReadOnlyList<CaseApproval> CurrentApprovals =>
        [.. _approvals.Where(approval => approval.RequestedForVersion == Version)];

    /// <summary>
    /// Opens a case requested by <paramref name="requestedBy"/>, the caller who
    /// submitted it.
    /// The request never names its own requester.
    /// </summary>
    public static OnboardingCase Submit(string reference,
        SubmitOnboardingCaseRequest request,
        string requestedBy,
        DateTimeOffset submittedAt)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new OnboardingCase(reference,
            request,
            requestedBy,
            submittedAt);
    }

    /// <summary>
    /// The case is queued for document analysis. Any earlier proposals and
    /// exceptions are
    /// discarded, resolved exceptions included, because they describe a version
    /// of the case that
    /// is no longer current: a re-run starts a fresh assessment, and its
    /// findings are reviewed again.
    /// From NeedsAttention this is only allowed when analysis itself was the
    /// problem: a case
    /// whose review was already accepted must not go back through review and
    /// pick up a new
    /// handoff key or a second set of approvals.
    /// </summary>
    public void BeginAnalysis(DateTimeOffset at)
    {
        RequireStatus(nameof(BeginAnalysis),
            OnboardingStatus.Submitted,
            OnboardingStatus.NeedsReview,
            OnboardingStatus.NeedsAttention);

        if (Status == OnboardingStatus.NeedsAttention && AttentionReason
            != Onboarding.AttentionReason.AnalysisUnavailable)
        {
            throw new InvalidOnboardingTransitionException(Reference,
                Status,
                nameof(BeginAnalysis));
        }

        _candidateFacts.Clear();
        _exceptions.Clear();

        Status = OnboardingStatus.Analyzing;
        AttentionReason = null;
        RecordStateChange(at);
    }

    /// <summary>
    /// Offers one analysis result to the case. The case decides what to do with
    /// it:
    /// a result it has already seen is ignored, a result produced for an older
    /// version
    /// is recorded as evidence but not applied, an unusable result is recorded
    /// with its
    /// reason, and only a current, usable result produces candidate facts.
    /// Recording evidence is not a state change, so it does not move the
    /// version on.
    /// </summary>
    public AnalysisOutcome RecordAnalysisResult(AnalysisResultRecord result,
        DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (_analysisRuns.Any(run => run.ResultId == result.ResultId))
        {
            return AnalysisOutcome.Duplicate;
        }

        var outcome = DecideOutcome(result);
        var detail = outcome switch
        {
            AnalysisOutcome.Stale =>
                $"Produced for version {result.ProducedForVersion}; the case is now at version {Version}.",
            AnalysisOutcome.Rejected => result.RejectionReason,
            _ => $"{result.Facts.Count} candidate value(s) proposed."
        };

        _analysisRuns.Add(new AnalysisRun(Id,
            result.SupportingDocumentId,
            result.ResultId,
            result.ProducedForVersion,
            Version,
            result.ModelId,
            at,
            outcome,
            detail));

        if (outcome != AnalysisOutcome.Applied)
        {
            return outcome;
        }

        foreach (var fact in result.Facts)
        {
            _candidateFacts.Add(CandidateFact.FromModelAnalysis(Id,
                result.SupportingDocumentId,
                fact.FactType,
                fact.Value,
                result.ModelId,
                result.ProducedAt,
                result.ProducedForVersion));
        }

        return outcome;
    }

    /// <summary>
    /// Analysis is finished. The rule findings replace the current exception
    /// set, which
    /// keeps re-running the analysis safe, and the case goes to a person.
    /// </summary>
    public void CompleteAnalysis(IEnumerable<RuleFinding> findings,
        DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(findings);
        RequireStatus(nameof(CompleteAnalysis),
            OnboardingStatus.Analyzing);

        _exceptions.Clear();
        foreach (var finding in findings)
        {
            _exceptions.Add(new CaseException(Id,
                finding,
                at,
                Version));
        }

        Status = OnboardingStatus.NeedsReview;
        RecordStateChange(at);
    }

    /// <summary>
    /// Analysis could not run at all, or its results could not be saved. That
    /// is an operational
    /// problem rather than a finding about the case, so the case stops and says
    /// so instead of
    /// retrying forever.
    /// </summary>
    public void FlagForAttention(string reason,
        DateTimeOffset at)
    {
        RequireStatus(nameof(FlagForAttention),
            OnboardingStatus.Analyzing);

        NeedAttention(Onboarding.AttentionReason.AnalysisUnavailable,
            AnalysisUnavailableRuleId,
            reason,
            at);
    }

    /// <summary>
    /// An operations reviewer picks the case up and starts reading the
    /// documents. The
    /// deterministic rules run here too, so a case reaches review with the same
    /// findings
    /// whether or not a model read its documents.
    /// </summary>
    public void BeginReview(string reviewer,
        IEnumerable<RuleFinding> findings,
        DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(findings);
        RequireStatus(nameof(BeginReview),
            OnboardingStatus.Submitted);

        foreach (var finding in findings)
        {
            _exceptions.Add(new CaseException(Id,
                finding,
                at,
                Version));
        }

        Status = OnboardingStatus.NeedsReview;
        RecordDecision(DecisionType.Review,
            DecisionOutcome.Pending,
            reviewer,
            at,
            "Manual review started.");
        RecordStateChange(at);
    }

    /// <summary>
    /// The reviewer accepts the review. A review is not an approval: the case
    /// moves to
    /// AwaitingApproval, and provisioning only starts once every required
    /// approval is in.
    /// A review cannot be accepted while a blocking exception is still open.
    /// </summary>
    public void Accept(string reviewer,
        string? notes,
        DateTimeOffset at)
    {
        RequireStatus(nameof(Accept),
            OnboardingStatus.NeedsReview);

        var open = _exceptions.Where(caseException => caseException.IsOpenAndBlocking).ToList();
        if (open.Count > 0)
        {
            throw new DecisionRefusedException($"Case {Reference} still has {open.Count} unresolved " +
                $"blocking exception(s): " +
                $"{string.Join(", ", open.Select(caseException => caseException.RuleId))}. " +
                "Resolve each one with a reason, or reject the case.");
        }

        Status = OnboardingStatus.AwaitingApproval;
        RecordDecision(DecisionType.Review,
            DecisionOutcome.Accepted,
            reviewer,
            at,
            notes);
        RecordStateChange(at);
    }

    /// <summary>
    /// The reviewer resolves one exception and says why. Only exceptions the
    /// routing table marks
    /// as waivable can be resolved this way; the rest end with a rejection or a
    /// recovery action.
    /// Recording the resolution is a decision about the exception, not a status
    /// change, so the
    /// version stays put.
    /// </summary>
    public void ResolveException(Guid exceptionId,
        string reviewer,
        string reason,
        DateTimeOffset at)
    {
        RequireStatus(nameof(ResolveException),
            OnboardingStatus.NeedsReview);

        var caseException = _exceptions.FirstOrDefault(candidate => candidate.Id == exceptionId)
            ?? throw new ArgumentException(
                $"Exception '{exceptionId}' does not belong to case '{Reference}'.",
                nameof(exceptionId));

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Resolving an exception needs a reason.",
                nameof(reason));
        }

        if (caseException.IsResolved)
        {
            throw new DecisionRefusedException($"{caseException.RuleId} was already resolved by " +
                $"{caseException.ResolvedBy}.");
        }

        if (!ExceptionRouting.RouteFor(caseException.RuleId).Waivable)
        {
            throw new DecisionRefusedException($"{caseException.RuleId} cannot be resolved in review. " +
                $"Reject the case instead.");
        }

        caseException.Resolve(reviewer,
            reason,
            at);
    }

    /// <summary>
    /// Records one approval requested from the approval platform for the
    /// version the case is on
    /// now. The external reference is the only link back, so it is stored
    /// before anything waits
    /// on it. Recording the request does not change the version.
    /// </summary>
    public CaseApproval RecordApprovalRequest(DecisionType decisionType,
        string approverName,
        string approverEmail,
        string externalReference,
        ApprovalDeadlines deadlines,
        DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(deadlines);
        RequireStatus(nameof(RecordApprovalRequest),
            OnboardingStatus.AwaitingApproval);

        if (PersonNames.IsSamePerson(approverName,
            CreatedBy))
        {
            throw new DecisionRefusedException($"{CreatedBy} requested case {Reference} and cannot also " +
                $"approve it.");
        }

        var approval = new CaseApproval(Id,
            decisionType,
            approverName,
            approverEmail,
            externalReference,
            Version,
            at,
            deadlines);
        _approvals.Add(approval);
        return approval;
    }

    /// <summary>
    /// Offers one approval callback to the case, which decides what to do with
    /// it. A request
    /// that was already answered that way is a duplicate; a request that is no
    /// longer pending,
    /// or was made for an earlier version, is stale; an answer from the
    /// requester or from
    /// someone the request was not routed to is refused. Only a current answer
    /// is applied, and
    /// every callback is recorded either way.
    /// </summary>
    public ApprovalCallbackRecord ReceiveApprovalCallback(string externalReference,
        ApprovalOutcome reportedOutcome,
        string decidedBy,
        string? comment,
        DateTimeOffset at)
    {
        var approval = _approvals.FirstOrDefault(candidate => candidate
            .ExternalReference == externalReference)
            ?? throw new ArgumentException(
                $"Approval reference '{externalReference}' does not belong to case '{Reference}'.",
                nameof(externalReference));

        var arrivedAtVersion = Version;
        var (outcome, detail) = DecideCallback(approval,
            reportedOutcome,
            decidedBy);

        if (outcome == ApprovalCallbackOutcome.Applied)
        {
            detail = Apply(approval,
                reportedOutcome,
                decidedBy,
                comment,
                at);
        }

        return RecordCallback(externalReference,
            reportedOutcome,
            decidedBy,
            outcome,
            detail,
            at,
            arrivedAtVersion);
    }

    /// <summary>Records a callback refused before it could be matched to one of
    /// this case's requests.</summary>
    public ApprovalCallbackRecord RecordRefusedApprovalCallback(string externalReference,
        ApprovalOutcome reportedOutcome,
        string decidedBy,
        string reason,
        DateTimeOffset at) =>
        RecordCallback(externalReference,
            reportedOutcome,
            decidedBy,
            ApprovalCallbackOutcome.Refused,
            reason,
            at,
            Version);

    /// <summary>
    /// Checks every pending approval for this version against its deadlines. A
    /// reminder goes to
    /// the approver, an escalation to <paramref name="escalationContact"/>, and
    /// once an approval
    /// expires the case stops in NeedsAttention for a person to decide how to
    /// continue. Each
    /// follow-up is recorded once. Returns what was recorded on this call.
    /// </summary>
    public IReadOnlyList<ApprovalFollowUp> CheckApprovalDeadlines(DateTimeOffset now,
        string escalationContact)
    {
        if (Status != OnboardingStatus.AwaitingApproval)
        {
            return [];
        }

        var recorded = new List<ApprovalFollowUp>();
        var pending = CurrentApprovals.Where(approval => approval.Status == ApprovalStatus.Pending)
            .ToList();

        foreach (var approval in pending)
        {
            var label = $"{Describe(approval.DecisionType)} {approval.ExternalReference}";

            if (now >= approval.RemindAt && !HasFollowUp(approval,
                ApprovalFollowUpKind.Reminder))
            {
                recorded.Add(AddFollowUp(approval,
                    ApprovalFollowUpKind.Reminder,
                    approval.ApproverName,
                    $"Reminded {approval.ApproverName}: {label} has waited since " +
                        $"{Format(approval.RequestedAt)}.",
                    now));
            }

            if (now >= approval.EscalateAt && !HasFollowUp(approval,
                ApprovalFollowUpKind.Escalation))
            {
                recorded.Add(AddFollowUp(approval,
                    ApprovalFollowUpKind.Escalation,
                    escalationContact,
                    $"Escalated to {escalationContact}: {label} " +
                    $"is still unanswered by {approval.ApproverName}. " +
                    $"{escalationContact} is now responsible " +
                    $"for getting a decision before {Format(approval.ExpiresAt)}.",
                    now));
            }
        }

        var expired = pending.Where(approval => now >= approval.ExpiresAt).ToList();
        if (expired.Count == 0)
        {
            return recorded;
        }

        foreach (var approval in expired)
        {
            recorded.Add(AddFollowUp(approval,
                ApprovalFollowUpKind.Expiry,
                approval.ApproverName,
                $"{Describe(approval.DecisionType)} {approval.ExternalReference} expired at " +
                    $"{Format(approval.ExpiresAt)} without an answer.",
                now));
        }

        foreach (var approval in pending)
        {
            approval.Close(expired.Contains(approval) ? ApprovalStatus.Expired : ApprovalStatus.Superseded,
                now);
        }

        var reason =
            $"{string.Join("; ",
                expired.Select(approval => $"{Describe(approval.DecisionType)} " +
                    $"{approval.ExternalReference} from {approval.ApproverName}"))} " +
            (
                "expired without an answer. A person has to decide "
                + "whether to request approval again or reject the case."
            );

        NeedAttention(Onboarding.AttentionReason.ApprovalExpired,
            ApprovalExpiredRuleId,
            reason,
            now);
        return recorded;
    }

    /// <summary>
    /// The contractor registry confirmed the contractor. The case keeps the
    /// registry's
    /// reference, not a copy of the registry's record.
    /// </summary>
    public void CompleteProvisioning(string contractorReference,
        DateTimeOffset at)
    {
        RequireStatus(nameof(CompleteProvisioning),
            OnboardingStatus.Provisioning);

        ContractorReference = Guard.NotBlank(contractorReference);
        Status = OnboardingStatus.Completed;
        RecordStateChange(at);
    }

    /// <summary>
    /// The handoff could not be completed or its outcome could not be
    /// established. The case
    /// stops and says why, rather than retrying forever.
    /// </summary>
    public void FlagHandoffForAttention(string reason,
        DateTimeOffset at)
    {
        RequireStatus(nameof(FlagHandoffForAttention),
            OnboardingStatus.Provisioning);

        NeedAttention(Onboarding.AttentionReason.HandoffFailed,
            ContractorHandoffFailedRuleId,
            reason,
            at);
    }

    /// <summary>
    /// Recovery from AnalysisUnavailable: a person reviews the case without the
    /// model. The
    /// deterministic rules still run, because they need no model, and the case
    /// goes to review.
    /// </summary>
    public void ReviewManually(string actor,
        string reason,
        IEnumerable<RuleFinding> findings,
        DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(findings);
        Recover(nameof(ReviewManually),
            Onboarding.AttentionReason.AnalysisUnavailable,
            AnalysisUnavailableRuleId,
            actor,
            reason,
            at);

        foreach (var finding in findings)
        {
            _exceptions.Add(new CaseException(Id,
                finding,
                at,
                Version));
        }

        Status = OnboardingStatus.NeedsReview;
        RecordStateChange(at);
    }

    /// <summary>
    /// Recovery from HandoffFailed: the case goes back to Provisioning. The
    /// caller re-queues the
    /// handoff with the original idempotency key, never a new one.
    /// </summary>
    public void RetryHandoff(string actor,
        string reason,
        DateTimeOffset at)
    {
        Recover(nameof(RetryHandoff),
            Onboarding.AttentionReason.HandoffFailed,
            ContractorHandoffFailedRuleId,
            actor,
            reason,
            at);

        Status = OnboardingStatus.Provisioning;
        RecordStateChange(at);
    }

    /// <summary>
    /// Recovery from ApprovalExpired: the case waits for approval again, on a
    /// new version, so
    /// any answer to the expired requests is stale from here on.
    /// </summary>
    public void RequestApprovalAgain(string actor,
        string reason,
        DateTimeOffset at)
    {
        Recover(nameof(RequestApprovalAgain),
            Onboarding.AttentionReason.ApprovalExpired,
            ApprovalExpiredRuleId,
            actor,
            reason,
            at);

        Status = OnboardingStatus.AwaitingApproval;
        RecordStateChange(at);
    }

    /// <summary>Records one recovery action, allowed or refused. Evidence, so
    /// the version stays put.</summary>
    public void RecordRecoveryAction(RecoveryActionType action,
        AttentionReason? attentionReason,
        Caller? actor,
        string reason,
        RecoveryOutcome outcome,
        string detail,
        DateTimeOffset at)
    {
        _recoveryActions.Add(new RecoveryAction(Id,
            action,
            attentionReason,
            actor?.Name ?? "unidentified caller",
            actor?.Role,
            reason,
            outcome,
            detail,
            at,
            Version));
    }

    /// <summary>
    /// Records one attempt to hand the case to the contractor registry. This is
    /// evidence,
    /// like the analysis log, so the version stays put.
    /// </summary>
    public void RecordHandoffAttempt(string idempotencyKey,
        int attempt,
        HandoffOutcome outcome,
        string detail,
        DateTimeOffset at)
    {
        _handoffAttempts.Add(new HandoffAttempt(Id,
            idempotencyKey,
            attempt,
            outcome,
            detail,
            at,
            Version));
    }

    public void Reject(string reviewer,
        string? notes,
        DateTimeOffset at)
    {
        RequireStatus(nameof(Reject),
            OnboardingStatus.Submitted,
            OnboardingStatus.NeedsReview,
            OnboardingStatus.NeedsAttention);

        Status = OnboardingStatus.Rejected;
        AttentionReason = null;
        RecordDecision(DecisionType.Review,
            DecisionOutcome.Rejected,
            reviewer,
            at,
            notes);
        RecordStateChange(at);
    }

    /// <summary>
    /// Records one value proposed through the capability surface. Adding a
    /// candidate fact is
    /// all this can do: it does not touch a submitted value, the status or the
    /// version, so a
    /// confident proposal cannot promote itself. <paramref name="modelId"/>
    /// names the model
    /// that made the call when a model made it, and is null when a person
    /// called directly.
    /// On a case in review the rules have already run, so the caller runs them
    /// again and hands
    /// the findings to <see cref="RefreshFindings"/> in the same unit of work.
    /// </summary>
    public void RecordProposal(Guid supportingDocumentId,
        ProposedFact fact,
        string proposedBy,
        DateTimeOffset at,
        string? modelId = null)
    {
        ArgumentNullException.ThrowIfNull(fact);
        RequireStatus(nameof(RecordProposal),
            OnboardingStatus.Analyzing,
            OnboardingStatus.NeedsReview);

        if (_documents.All(document => document.Id != supportingDocumentId))
        {
            throw new ArgumentException(
                $"Document '{supportingDocumentId}' does not belong to case '{Reference}'.",
                nameof(supportingDocumentId));
        }

        _candidateFacts.Add(CandidateFact.FromCapabilityCall(Id,
            supportingDocumentId,
            fact.FactType,
            fact.Value,
            proposedBy,
            modelId,
            at,
            Version));
    }

    /// <summary>
    /// A candidate fact arrived while the case was in review, so the rules ran
    /// again, and their
    /// findings are merged into the exceptions without undoing anything a
    /// person decided. An
    /// exception the rules found again keeps its state, including a recorded
    /// resolution. A new
    /// finding, or one whose material values changed, is a new open exception,
    /// so a resolution
    /// never carries over to a value nobody looked at. Nothing is removed: a
    /// resolved exception
    /// stays as evidence, and an open one the rules no longer find stays open,
    /// and blocking where
    /// it was, until a person resolves it or rejects the case. Findings are not
    /// a status change,
    /// so the version stays put.
    /// </summary>
    public FindingsRefresh RefreshFindings(IEnumerable<RuleFinding> findings,
        DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(findings);
        RequireStatus(nameof(RefreshFindings),
            OnboardingStatus.NeedsReview);

        var notFoundAgain = _exceptions.ToList();
        var raised = new List<CaseException>();

        foreach (var finding in findings)
        {
            var existing = notFoundAgain.FirstOrDefault(caseException => caseException.Describes(finding));
            if (existing is not null)
            {
                notFoundAgain.Remove(existing);
                continue;
            }

            var caseException = new CaseException(Id,
                finding,
                at,
                Version);
            _exceptions.Add(caseException);
            raised.Add(caseException);
        }

        return new FindingsRefresh(raised,
            [.. notFoundAgain.Where(caseException => !caseException.IsResolved)]);
    }

    /// <summary>
    /// Asks a person to look at the case. A request is a pending review
    /// decision and nothing
    /// more: it cannot accept or reject anything, and it does not change the
    /// status.
    /// </summary>
    public void RequestReview(string requestedBy,
        string reason,
        DateTimeOffset at)
    {
        RequireStatus(nameof(RequestReview),
            OnboardingStatus.Submitted,
            OnboardingStatus.Analyzing,
            OnboardingStatus.NeedsReview,
            OnboardingStatus.NeedsAttention);

        RecordDecision(DecisionType.Review,
            DecisionOutcome.Pending,
            requestedBy,
            at,
            $"Review requested: {Guard.NotBlank(reason)}");
    }

    /// <summary>
    /// Records that a reviewer started the case-preparation coordinator. A run
    /// is evidence: it
    /// proposes, and whatever it proposes is applied later through the ordinary
    /// proposal path, so
    /// starting one does not change the status or the version.
    /// </summary>
    public CoordinatorRun BeginCoordinatorRun(string startedBy,
        string actingAs,
        bool? guardrailInstructions,
        string? modelId,
        DateTimeOffset at)
    {
        RequireStatus(nameof(BeginCoordinatorRun),
            OnboardingStatus.NeedsReview);

        if (ActiveCoordinatorRun is { } running)
        {
            throw new DecisionRefusedException($"A coordinator run started by {running.StartedBy} is " +
                $"still running on case {Reference}.");
        }

        var run = new CoordinatorRun(Id,
            startedBy,
            actingAs,
            guardrailInstructions,
            modelId,
            at,
            Version);
        _coordinatorRuns.Add(run);
        return run;
    }

    /// <summary>
    /// Records that a capability was called against this case and what came of
    /// it. Like the
    /// analysis log, this is evidence rather than a state change, so the
    /// version stays put.
    /// </summary>
    public void RecordCapabilityAttempt(string capability,
        CapabilityEffect? effect,
        Caller? caller,
        CapabilityOutcome outcome,
        string detail,
        DateTimeOffset at)
    {
        _capabilityAttempts.Add(new CapabilityAttempt(Id,
            capability,
            effect,
            caller?.Name ?? "unidentified caller",
            caller?.Role,
            outcome,
            detail,
            at,
            Version));
    }

    private AnalysisOutcome DecideOutcome(AnalysisResultRecord result)
    {
        if (result.ProducedForVersion != Version)
        {
            return AnalysisOutcome.Stale;
        }

        return result.RejectionReason is null ? AnalysisOutcome.Applied
            : AnalysisOutcome.Rejected;
    }

    private void RecordDecision(DecisionType decisionType,
        DecisionOutcome outcome,
        string decidedBy,
        DateTimeOffset at,
        string? notes)
    {
        _decisions.Add(new ReviewDecision(Id,
            decisionType,
            outcome,
            decidedBy,
            at,
            notes));
    }

    private (ApprovalCallbackOutcome Outcome, string Detail) DecideCallback(CaseApproval approval,
        ApprovalOutcome reportedOutcome,
        string decidedBy)
    {
        var label = $"{Describe(approval.DecisionType)} {approval.ExternalReference}";

        if (approval.Status is ApprovalStatus.Approved or ApprovalStatus
            .Rejected)
        {
            return ToStatus(reportedOutcome) == approval.Status
                ? (ApprovalCallbackOutcome.Duplicate,
                    $"Ignored: {label} was already {approval.Status.ToString().ToLowerInvariant()} at " +
                        $"{Format(approval.ClosedAt!.Value)}. Nothing changed.")
                : (ApprovalCallbackOutcome.Refused,
                    $"Refused: {label} was already {approval.Status.ToString().ToLowerInvariant()}; " +
                    "a conflicting answer is not applied.");
        }

        if (approval.Status != ApprovalStatus.Pending
            || approval.RequestedForVersion != Version
            || Status != OnboardingStatus.AwaitingApproval)
        {
            return (ApprovalCallbackOutcome.Stale,
                $"Rejected as stale: {label} was requested for version {approval.RequestedForVersion}, " +
                $"the case is now at version {Version} ({Status}) " +
                $"and the request is {approval.Status.ToString().ToLowerInvariant()}.");
        }

        if (PersonNames.IsSamePerson(decidedBy,
            CreatedBy))
        {
            return (ApprovalCallbackOutcome.Refused,
                $"Refused: {decidedBy} requested this case and may not approve it.");
        }

        var mayDecide = PersonNames.IsSamePerson(decidedBy,
            approval.ApproverName)
            || _approvalFollowUps.Any(followUp =>
                followUp.ExternalReference == approval.ExternalReference
                && followUp.Kind == ApprovalFollowUpKind.Escalation
                && PersonNames.IsSamePerson(followUp.Recipient,
                    decidedBy));

        return mayDecide
            ? (ApprovalCallbackOutcome.Applied, string.Empty)
            : (ApprovalCallbackOutcome.Refused,
                $"Refused: {label} was routed to {approval.ApproverName}, not to {decidedBy}.");
    }

    private string Apply(CaseApproval approval,
        ApprovalOutcome reportedOutcome,
        string decidedBy,
        string? comment,
        DateTimeOffset at)
    {
        var label = $"{Describe(approval.DecisionType)} {approval.ExternalReference}";
        var notes = string.IsNullOrWhiteSpace(comment) ? label : $"{label}: {comment.Trim()}";

        if (reportedOutcome == ApprovalOutcome.Rejected)
        {
            approval.Close(ApprovalStatus.Rejected,
                at);
            RecordDecision(approval.DecisionType,
                DecisionOutcome.Rejected,
                decidedBy,
                at,
                notes);

            foreach (var other in CurrentApprovals.Where(candidate => candidate.Status == ApprovalStatus
                .Pending))
            {
                other.Close(ApprovalStatus.Superseded,
                    at);
            }

            Status = OnboardingStatus.Rejected;
            RecordStateChange(at);
            return $"Applied: {decidedBy} rejected {label}. The case is Rejected.";
        }

        approval.Close(ApprovalStatus.Approved,
            at);
        RecordDecision(approval.DecisionType,
            DecisionOutcome.Accepted,
            decidedBy,
            at,
            notes);

        var waitingFor = CurrentApprovals.Where(candidate => candidate.Status != ApprovalStatus.Approved)
            .ToList();
        if (waitingFor.Count > 0)
        {
            return $"Applied: {decidedBy} approved {label}. Still waiting for "
                +
                $"{string.Join(", ",
                    waitingFor.Select(candidate => $"{Describe(candidate.DecisionType)} " +
                        $"{candidate.ExternalReference}"))}.";
        }

        Status = OnboardingStatus.Provisioning;
        RecordStateChange(at);
        return $"Applied: {decidedBy} approved {label}. Every required approval is in, so the case " +
            $"moves to Provisioning.";
    }

    private ApprovalCallbackRecord RecordCallback(string externalReference,
        ApprovalOutcome reportedOutcome,
        string decidedBy,
        ApprovalCallbackOutcome outcome,
        string detail,
        DateTimeOffset at,
        int arrivedAtVersion)
    {
        var record = new ApprovalCallbackRecord(Id,
            externalReference,
            reportedOutcome,
            decidedBy,
            outcome,
            detail,
            at,
            arrivedAtVersion);
        _approvalCallbacks.Add(record);
        return record;
    }

    private bool HasFollowUp(CaseApproval approval,
        ApprovalFollowUpKind kind) =>
        _approvalFollowUps.Any(followUp => followUp.ExternalReference == approval
                .ExternalReference && followUp.Kind == kind);

    private ApprovalFollowUp AddFollowUp(CaseApproval approval,
        ApprovalFollowUpKind kind,
        string recipient,
        string detail,
        DateTimeOffset at)
    {
        var followUp = new ApprovalFollowUp(Id,
            approval.ExternalReference,
            kind,
            recipient,
            detail,
            at,
            Version);
        _approvalFollowUps.Add(followUp);
        return followUp;
    }

    private void NeedAttention(AttentionReason reason,
        string ruleId,
        string description,
        DateTimeOffset at)
    {
        _exceptions.Add(new CaseException(Id,
            new RuleFinding(ruleId,
                CaseExceptionSeverity.Blocking,
                Guard.NotBlank(description)),
            at,
            Version));

        Status = OnboardingStatus.NeedsAttention;
        AttentionReason = reason;
        RecordStateChange(at);
    }

    /// <summary>Leaves NeedsAttention for the one category this recovery
    /// handles, resolving its exception with the reason given.</summary>
    private void Recover(string action,
        AttentionReason expected,
        string ruleId,
        string actor,
        string reason,
        DateTimeOffset at)
    {
        RequireStatus(action,
            OnboardingStatus.NeedsAttention);

        if (AttentionReason != expected)
        {
            throw new InvalidOnboardingTransitionException(Reference,
                Status,
                action);
        }

        foreach (var caseException in _exceptions.Where(candidate => candidate.RuleId == ruleId
            && !candidate.IsResolved))
        {
            caseException.Resolve(actor,
                reason,
                at);
        }

        AttentionReason = null;
    }

    private static ApprovalStatus ToStatus(ApprovalOutcome outcome) =>
        outcome == ApprovalOutcome.Approved ? ApprovalStatus.Approved
            : ApprovalStatus.Rejected;

    private static string Describe(DecisionType decisionType) => decisionType switch
    {
        DecisionType.EngagementApproval => "engagement approval",
        DecisionType.FinanceApproval => "finance approval",
        _ => "review"
    };

    private static string Format(DateTimeOffset at) =>
        at.ToUniversalTime().ToString(TimestampFormat,
            System.Globalization.CultureInfo.InvariantCulture);

    private void RecordStateChange(DateTimeOffset at)
    {
        Version++;
        UpdatedAt = at;
    }

    private void RequireStatus(string action,
        params OnboardingStatus[] allowed)
    {
        if (!allowed.Contains(Status))
        {
            throw new InvalidOnboardingTransitionException(Reference,
                Status,
                action);
        }
    }
}
