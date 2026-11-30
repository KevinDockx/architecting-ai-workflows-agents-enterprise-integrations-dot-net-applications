using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Web.Identity;

/// <summary>
/// The people who act on onboarding cases, and the role each one holds. The
/// role belongs
/// to the person, so choosing who is acting also decides what they may do.
/// </summary>
public static class KnownCallers
{
    public static IReadOnlyList<Caller> All { get; } =
    [
        new("Dana Okafor (operations)",
            CallerRole.OperationsReviewer),
        new("Marek Hollands (engagement manager)",
            CallerRole.EngagementManager),
        new("Lena Brandt (finance)",
            CallerRole.FinanceApprover)
    ];

    public static Caller? Find(string? name) =>
        All.FirstOrDefault(caller => string.Equals(caller.Name,
            name,
            StringComparison.Ordinal));
}
