using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Web.Pages;

public static class CapabilityDisplay
{
    public static string Effect(CapabilityEffect? effect) => effect switch
    {
        CapabilityEffect.Read => "read",
        CapabilityEffect.Propose => "propose",
        CapabilityEffect.ReversibleUpdate => "reversible update",
        CapabilityEffect.ConsequentialAction => "consequential action",
        CapabilityEffect.Request => "request",
        CapabilityEffect.Handoff => "handoff",
        _ => "unclassified"
    };

    public static string Role(CallerRole? role) => role is { } known ? CallerRoleNames.Display(known)
        : "none";

    public static string Roles(IEnumerable<CallerRole> roles) => string.Join(", ",
        roles.Select(role => Role(role)));

    public static string Statuses(IReadOnlyCollection<OnboardingStatus> statuses) =>
        statuses.Count == Enum.GetValues<OnboardingStatus>().Length
            ? "any status" : string.Join(", ",
                statuses);

    public static string OutcomeBadge(CapabilityOutcome outcome) => outcome switch
    {
        CapabilityOutcome.Completed => "text-bg-success",
        CapabilityOutcome.Rejected => "text-bg-danger",
        _ => "text-bg-warning"
    };
}
