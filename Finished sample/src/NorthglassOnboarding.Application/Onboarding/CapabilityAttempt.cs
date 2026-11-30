using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Evidence that a capability was called against this case: who called it, what
/// it was
/// allowed to do, and what happened. Refusals are recorded as well, because
/// "somebody tried
/// and the application said no" is exactly what an audit has to be able to
/// show.
/// </summary>
public sealed class CapabilityAttempt
{
    private const int MaximumDetailLength = 1000;

    private CapabilityAttempt()
    {
    }

    internal CapabilityAttempt(Guid onboardingCaseId,
        string capability,
        CapabilityEffect? effect,
        string callerName,
        CallerRole? callerRole,
        CapabilityOutcome outcome,
        string detail,
        DateTimeOffset attemptedAt,
        int caseVersion)
    {
        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        Capability = Guard.NotBlank(capability);
        Effect = effect;
        CallerName = Guard.NotBlank(callerName);
        CallerRole = callerRole;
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

    public string Capability { get; private set; } = string.Empty;

    /// <summary>Null only when the name was not a registered
    /// capability.</summary>
    public CapabilityEffect? Effect { get; private set; }

    public string CallerName { get; private set; } = string.Empty;

    /// <summary>Null when the host did not identify a caller.</summary>
    public CallerRole? CallerRole { get; private set; }

    public CapabilityOutcome Outcome { get; private set; }

    public string Detail { get; private set; } = string.Empty;

    public DateTimeOffset AttemptedAt { get; private set; }

    public int CaseVersion { get; private set; }
}
