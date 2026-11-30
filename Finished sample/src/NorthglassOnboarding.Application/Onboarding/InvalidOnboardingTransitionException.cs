namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Thrown when something asks an onboarding case to do a thing its current
/// status does not allow.
/// </summary>
public sealed class InvalidOnboardingTransitionException(string reference,
    OnboardingStatus status,
    string action)
    : InvalidOperationException($"Onboarding case '{reference}' is in status '{status}' and cannot " +
        $"perform '{action}'.")
{
    public string Reference { get; } = reference;

    public OnboardingStatus Status { get; } = status;

    public string Action { get; } = action;
}
