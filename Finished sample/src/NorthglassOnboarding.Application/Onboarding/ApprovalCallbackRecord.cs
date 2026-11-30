namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Evidence that an approval callback reached this case and what the case did
/// with it.
/// Duplicates, stale answers and refusals are recorded too, because "we
/// received it and did
/// not apply it" is exactly what an audit needs to see.
/// </summary>
public sealed class ApprovalCallbackRecord
{
    private const int MaximumDetailLength = 1000;

    private ApprovalCallbackRecord()
    {
    }

    internal ApprovalCallbackRecord(Guid onboardingCaseId,
        string externalReference,
        ApprovalOutcome reportedOutcome,
        string decidedBy,
        ApprovalCallbackOutcome outcome,
        string detail,
        DateTimeOffset receivedAt,
        int caseVersion)
    {
        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        ExternalReference = Guard.NotBlank(externalReference);
        ReportedOutcome = reportedOutcome;
        DecidedBy = string.IsNullOrWhiteSpace(decidedBy) ? "not stated" : decidedBy.Trim();
        Outcome = outcome;

        var trimmed = Guard.NotBlank(detail);
        Detail = trimmed.Length <= MaximumDetailLength ? trimmed : trimmed[
            ..MaximumDetailLength
        ];

        ReceivedAt = receivedAt;
        CaseVersion = caseVersion;
    }

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    public string ExternalReference { get; private set; } = string.Empty;

    /// <summary>What the platform said the approver decided.</summary>
    public ApprovalOutcome ReportedOutcome { get; private set; }

    /// <summary>Who the platform said decided.</summary>
    public string DecidedBy { get; private set; } = string.Empty;

    /// <summary>What the case did with it.</summary>
    public ApprovalCallbackOutcome Outcome { get; private set; }

    public string Detail { get; private set; } = string.Empty;

    public DateTimeOffset ReceivedAt { get; private set; }

    /// <summary>The version the case was on when the callback
    /// arrived.</summary>
    public int CaseVersion { get; private set; }
}
