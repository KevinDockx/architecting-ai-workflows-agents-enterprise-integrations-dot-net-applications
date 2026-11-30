using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Web.Identity;

/// <summary>
/// The caller context outside Development. The demo has no sign-in, so nobody
/// is identified
/// and every review action, recovery action and capability call is refused.
/// </summary>
public sealed class UnidentifiedCallerContext : ICallerContext
{
    public Caller? Current => null;
}
