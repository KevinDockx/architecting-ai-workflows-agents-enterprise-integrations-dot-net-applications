namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Evidence of one attempt to hand the case to the contractor registry: which
/// request it
/// was, what the registry said, and what the application concluded.
/// Reconciliations and
/// failures are recorded too, so the case can always show what happened during
/// the handoff.
/// </summary>
public sealed class HandoffAttempt
{
    private const int MaximumDetailLength = 1000;

    private HandoffAttempt()
    {
    }

    internal HandoffAttempt(Guid onboardingCaseId,
        string idempotencyKey,
        int attempt,
        HandoffOutcome outcome,
        string detail,
        DateTimeOffset attemptedAt,
        int caseVersion)
    {
        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        IdempotencyKey = Guard.NotBlank(idempotencyKey);
        Attempt = attempt;
        Outcome = outcome;

        var trimmed = Guard.NotBlank(detail);
        Detail = trimmed.Length <= MaximumDetailLength ? trimmed : trimmed[
            ..MaximumDetailLength
        ];

        AttemptedAt = attemptedAt;
        CaseVersion = caseVersion;
    }

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    public string IdempotencyKey { get; private set; } = string.Empty;

    public int Attempt { get; private set; }

    public HandoffOutcome Outcome { get; private set; }

    public string Detail { get; private set; } = string.Empty;

    public DateTimeOffset AttemptedAt { get; private set; }

    public int CaseVersion { get; private set; }
}
