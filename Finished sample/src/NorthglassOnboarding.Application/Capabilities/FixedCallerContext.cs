namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>
/// A caller the host decided on up front, such as an agent acting for the
/// reviewer who started
/// it. Like every other caller context, it never comes from a capability's
/// arguments.
/// </summary>
public sealed class FixedCallerContext(Caller caller) : ICallerContext
{
    public Caller? Current { get; } = caller ?? throw new ArgumentNullException(nameof(caller));
}
