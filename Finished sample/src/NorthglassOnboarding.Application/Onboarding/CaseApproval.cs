namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// One approval the case needs, requested from the approval platform for one
/// version of the
/// case. The external reference is the only link back: a callback is matched to
/// this record by
/// it, and only applies while the request is pending and the case is still on
/// that version.
/// </summary>
public sealed class CaseApproval
{
    private CaseApproval()
    {
    }

    internal CaseApproval(Guid onboardingCaseId,
        DecisionType decisionType,
        string approverName,
        string approverEmail,
        string externalReference,
        int requestedForVersion,
        DateTimeOffset requestedAt,
        ApprovalDeadlines deadlines)
    {
        if (decisionType == DecisionType.Review)
        {
            throw new ArgumentException("A review is not an approval.",
                nameof(decisionType));
        }

        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        DecisionType = decisionType;
        ApproverName = Guard.NotBlank(approverName);
        ApproverEmail = Guard.NotBlank(approverEmail);
        ExternalReference = Guard.NotBlank(externalReference);
        RequestedForVersion = requestedForVersion;
        RequestedAt = requestedAt;
        RemindAt = requestedAt + deadlines.ReminderAfter;
        EscalateAt = requestedAt + deadlines.EscalateAfter;
        ExpiresAt = requestedAt + deadlines.ExpireAfter;
        Status = ApprovalStatus.Pending;
    }

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    /// <summary>EngagementApproval or FinanceApproval. Never Review.</summary>
    public DecisionType DecisionType { get; private set; }

    public string ApproverName { get; private set; } = string.Empty;

    public string ApproverEmail { get; private set; } = string.Empty;

    /// <summary>The approval platform's reference for this request.</summary>
    public string ExternalReference { get; private set; } = string.Empty;

    public int RequestedForVersion { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public DateTimeOffset RemindAt { get; private set; }

    public DateTimeOffset EscalateAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public ApprovalStatus Status { get; private set; }

    /// <summary>When the request stopped being pending, whatever the
    /// reason.</summary>
    public DateTimeOffset? ClosedAt { get; private set; }

    internal void Close(ApprovalStatus status,
        DateTimeOffset at)
    {
        Status = status;
        ClosedAt = at;
    }
}

/// <summary>How long an approval may wait before a reminder, an escalation, and
/// expiry.</summary>
public sealed record ApprovalDeadlines(TimeSpan ReminderAfter,
    TimeSpan EscalateAfter,
    TimeSpan ExpireAfter);
