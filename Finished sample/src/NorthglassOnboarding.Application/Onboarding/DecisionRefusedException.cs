namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Thrown when a decision is refused: the caller may not take it, the case is
/// not in a status
/// it applies to, a blocking exception is still open, an exception may not be
/// waived, or the
/// person asked to approve is the person who requested the case. A refused
/// review action is
/// recorded on the case before this is thrown.
/// </summary>
public sealed class DecisionRefusedException(string message) : InvalidOperationException(message);
