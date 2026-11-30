using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Evidence of one recovery action on a case in NeedsAttention: who acted, in
/// which role, why,
/// and what came of it. Refused attempts are recorded as well.
/// </summary>
public sealed class RecoveryAction
{
    private const int MaximumDetailLength = 1000;

    private RecoveryAction()
    {
    }

    internal RecoveryAction(Guid onboardingCaseId,
        RecoveryActionType action,
        AttentionReason? attentionReason,
        string actorName,
        CallerRole? actorRole,
        string reason,
        RecoveryOutcome outcome,
        string detail,
        DateTimeOffset recordedAt,
        int caseVersion)
    {
        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        Action = action;
        AttentionReason = attentionReason;
        ActorName = Guard.NotBlank(actorName);
        ActorRole = actorRole;
        Reason = Guard.NotBlank(reason);
        Outcome = outcome;

        var trimmed = Guard.NotBlank(detail);
        Detail = trimmed.Length <= MaximumDetailLength ? trimmed : trimmed[
            ..MaximumDetailLength
        ];

        RecordedAt = recordedAt;
        CaseVersion = caseVersion;
    }

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    public RecoveryActionType Action { get; private set; }

    /// <summary>Why the case needed attention when the action was
    /// taken.</summary>
    public AttentionReason? AttentionReason { get; private set; }

    public string ActorName { get; private set; } = string.Empty;

    public CallerRole? ActorRole { get; private set; }

    /// <summary>The reason the person gave. Always required.</summary>
    public string Reason { get; private set; } = string.Empty;

    public RecoveryOutcome Outcome { get; private set; }

    public string Detail { get; private set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>The case version after the action.</summary>
    public int CaseVersion { get; private set; }
}
