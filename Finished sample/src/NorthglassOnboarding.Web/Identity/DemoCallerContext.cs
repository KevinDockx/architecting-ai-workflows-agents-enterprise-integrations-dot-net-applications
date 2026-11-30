using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Web.Identity;

/// <summary>
/// The demo's stand-in for authentication, registered only in Development. The
/// "Acting as"
/// selector in the layout keeps one of the <see cref="KnownCallers"/> in the
/// server-side
/// session, and every service reads the caller from here; no page handler
/// accepts one.
/// Production resolves the caller from the authenticated principal instead.
/// </summary>
public sealed class DemoCallerContext(IHttpContextAccessor httpContextAccessor) : ICallerContext
{
    private const string SessionKey = "Northglass.DemoCaller";

    /// <summary>
    /// The person chosen in "Acting as", or the operations reviewer until
    /// someone else is chosen.
    /// Background work has no request, so it has no caller.
    /// </summary>
    public Caller? Current =>
        httpContextAccessor.HttpContext?.Session is not { } session
            ? null
            : session.GetString(SessionKey) is { } name
                ? KnownCallers.Find(name)
                : KnownCallers.All[
                    0
                ];

    public void SwitchTo(Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);

        var session = httpContextAccessor.HttpContext?.Session
            ?? throw new InvalidOperationException(
                "The demo caller can only be switched during a request.");
        session.SetString(SessionKey,
            caller.Name);
    }
}
