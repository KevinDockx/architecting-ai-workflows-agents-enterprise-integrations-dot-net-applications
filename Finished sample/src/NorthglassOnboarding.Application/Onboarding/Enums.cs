namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// The lifecycle of an onboarding case. The manual baseline only ever uses
/// Submitted, NeedsReview, Completed and Rejected. The remaining values exist
/// because later stages of the process will need them.
/// </summary>
public enum OnboardingStatus
{
    Submitted,
    Analyzing,
    NeedsReview,
    AwaitingApproval,
    Provisioning,
    Completed,
    Rejected,
    NeedsAttention
}

public enum DocumentType
{
    SkillsProfile,
    StatementOfWork,
    InsuranceCertificate,
    Unknown
}

public enum DecisionType
{
    Review,
    EngagementApproval,
    FinanceApproval
}

public enum DecisionOutcome
{
    Pending,
    Accepted,
    Rejected
}

/// <summary>
/// The named values the model is allowed to propose for a case. Nothing here is
/// authoritative; every value is a proposal attached to the document it came
/// from.
/// </summary>
public enum CandidateFactType
{
    DetectedDocumentType,
    DailyRate,
    StartDate,
    EndDate,
    StatedRole,
    InsuranceExpiryDate,
    ObservedInconsistency
}

/// <summary>How a candidate fact reached the case.</summary>
public enum CandidateFactSource
{
    /// <summary>The document analysis produced it. A model read the
    /// document.</summary>
    ModelAnalysis,

    /// <summary>The RecordAnalysisProposal capability recorded it on a caller's
    /// behalf.</summary>
    CapabilityCall
}

/// <summary>
/// What the case did with one analysis result.
/// </summary>
public enum AnalysisOutcome
{
    Applied,
    Rejected,
    Stale,
    Duplicate
}

public enum CaseExceptionSeverity
{
    Warning,
    Blocking
}

/// <summary>Why a case in NeedsAttention stopped. Each category has its own way
/// forward.</summary>
public enum AttentionReason
{
    /// <summary>Document analysis could not run at all, or its results could
    /// not be saved.</summary>
    AnalysisUnavailable,

    /// <summary>The contractor registry handoff ran out of retries.</summary>
    HandoffFailed,

    /// <summary>A required approval was never answered.</summary>
    ApprovalExpired
}

/// <summary>Where one required approval stands.</summary>
public enum ApprovalStatus
{
    /// <summary>Requested and waiting for the approver.</summary>
    Pending,

    Approved,

    Rejected,

    /// <summary>The case moved on before the approver answered, so the request
    /// no longer counts.</summary>
    Superseded,

    /// <summary>Nobody answered before the expiry point.</summary>
    Expired
}

/// <summary>What an approver answered, as the approval platform reports
/// it.</summary>
public enum ApprovalOutcome
{
    Approved,
    Rejected
}

/// <summary>What the case did with one approval callback.</summary>
public enum ApprovalCallbackOutcome
{
    /// <summary>The callback was current and the answer was applied.</summary>
    Applied,

    /// <summary>The request had already been answered this way. Nothing
    /// changed.</summary>
    Duplicate,

    /// <summary>The case or the request had moved on. Nothing
    /// changed.</summary>
    Stale,

    /// <summary>The callback could not be trusted for this case: unknown
    /// reference, wrong case, or wrong approver.</summary>
    Refused
}

/// <summary>What the deadline check did about an unanswered approval.</summary>
public enum ApprovalFollowUpKind
{
    Reminder,
    Escalation,
    Expiry
}

/// <summary>The explicit ways forward from NeedsAttention.</summary>
public enum RecoveryActionType
{
    /// <summary>Analysis is unavailable, so a person reviews the case without
    /// the model.</summary>
    ReviewManually,

    /// <summary>Reconcile by the original idempotency key, then hand off again
    /// with the same key.</summary>
    RetryHandoff,

    /// <summary>Ask for the approvals again, at the current case
    /// version.</summary>
    RequestApprovalAgain,

    /// <summary>Stop the case.</summary>
    Reject
}

public enum RecoveryOutcome
{
    Completed,
    Refused
}

/// <summary>What came of one attempt to hand the case to the contractor
/// registry.</summary>
public enum HandoffOutcome
{
    /// <summary>The registry created the contractor and said so.</summary>
    Created,

    /// <summary>The registry already held a contractor for this idempotency
    /// key, so nothing was created.</summary>
    Reconciled,

    /// <summary>The attempt did not produce a contractor. It may be
    /// retried.</summary>
    Failed,

    /// <summary>Retries are exhausted. A person has to look at the
    /// case.</summary>
    GaveUp
}
