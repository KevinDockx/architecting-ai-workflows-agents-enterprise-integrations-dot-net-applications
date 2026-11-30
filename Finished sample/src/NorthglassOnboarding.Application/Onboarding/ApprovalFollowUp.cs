namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Evidence that an unanswered approval reached one of its deadlines: a
/// reminder to the
/// approver, an escalation to a named role, or expiry. An escalation changes
/// who is
/// responsible, so it is recorded like any other decision.
/// </summary>
public sealed class ApprovalFollowUp
{
    private ApprovalFollowUp()
    {
    }

    internal ApprovalFollowUp(Guid onboardingCaseId,
        string externalReference,
        ApprovalFollowUpKind kind,
        string recipient,
        string detail,
        DateTimeOffset recordedAt,
        int caseVersion)
    {
        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        ExternalReference = Guard.NotBlank(externalReference);
        Kind = kind;
        Recipient = Guard.NotBlank(recipient);
        Detail = Guard.NotBlank(detail);
        RecordedAt = recordedAt;
        CaseVersion = caseVersion;
    }

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    public string ExternalReference { get; private set; } = string.Empty;

    public ApprovalFollowUpKind Kind { get; private set; }

    /// <summary>Who was reminded, or who the approval was escalated
    /// to.</summary>
    public string Recipient { get; private set; } = string.Empty;

    public string Detail { get; private set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; private set; }

    public int CaseVersion { get; private set; }
}
