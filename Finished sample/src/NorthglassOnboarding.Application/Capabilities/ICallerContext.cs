namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>The person a capability runs on behalf of, and the role they
/// hold.</summary>
public sealed record Caller(string Name,
    CallerRole Role);

/// <summary>
/// Supplies the caller for the current piece of work. The host sets it from
/// whoever is
/// actually signed in or acting; it is never taken from a capability's
/// arguments, so
/// nothing a model writes can change who it is acting for.
/// </summary>
public interface ICallerContext
{
    /// <summary>The current caller, or null when the host has not identified
    /// one.</summary>
    Caller? Current { get; }
}
