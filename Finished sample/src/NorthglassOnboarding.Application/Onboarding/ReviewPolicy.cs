using System.Diagnostics.CodeAnalysis;
using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Who may take each review action, and on which cases. Like <see
/// cref="CapabilityPolicy"/>,
/// it is checked in code on every call, against the caller the host supplied
/// and the case as
/// it is stored, never against a name typed into a form. An action without a
/// rule is refused.
/// </summary>
public static class ReviewPolicy
{
    public const string BeginReview = nameof(BeginReview);

    public const string AcceptReview = nameof(AcceptReview);

    public const string RejectReview = nameof(RejectReview);

    public const string ResolveException = nameof(ResolveException);

    /// <summary>
    /// Queues the case for a fresh analysis. A re-run starts a fresh
    /// assessment, so it discards the
    /// current candidate facts and exceptions, resolved ones included, and the
    /// reviewer resolves
    /// whatever the new analysis finds. That is why it is a review action like
    /// the others.
    /// </summary>
    public const string RunAnalysis = nameof(RunAnalysis);

    public static IReadOnlyList<ReviewRule> Rules { get; } =
    [
        new(BeginReview,
            CapabilityEffect.ReversibleUpdate,
            [CallerRole.OperationsReviewer],
            [OnboardingStatus.Submitted]),

        // From NeedsAttention the case itself only allows it when analysis was
        // the problem.
        new(RunAnalysis,
            CapabilityEffect.ReversibleUpdate,
            [CallerRole.OperationsReviewer],
            [OnboardingStatus.Submitted, OnboardingStatus.NeedsReview,
                OnboardingStatus.NeedsAttention]),
        new(ResolveException,
            CapabilityEffect.ReversibleUpdate,
            [CallerRole.OperationsReviewer],
            [OnboardingStatus.NeedsReview]),
        new(AcceptReview,
            CapabilityEffect.ConsequentialAction,
            [CallerRole.OperationsReviewer],
            [OnboardingStatus.NeedsReview]),

        // A case in NeedsAttention is rejected through a recorded recovery
        // action, which needs a reason.
        new(RejectReview,
            CapabilityEffect.ConsequentialAction,
            [CallerRole.OperationsReviewer],
            [OnboardingStatus.Submitted, OnboardingStatus.NeedsReview])
    ];

    public static ReviewRule? RuleFor(string action) =>
        Rules.FirstOrDefault(rule => rule.Action == action);

    public static bool IsAllowed(string action,
        [NotNullWhen(
            true
        )] Caller? caller,
        OnboardingCase onboardingCase,
        [NotNullWhen(
            false
        )] out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(onboardingCase);

        refusal = Check(action,
            caller,
            onboardingCase);
        return refusal is null && caller is not null;
    }

    private static string? Check(string action,
        Caller? caller,
        OnboardingCase onboardingCase)
    {
        if (RuleFor(action) is not { } rule)
        {
            return $"{action} has no review rule.";
        }

        if (caller is null)
        {
            return $"No caller was identified, so {action} was refused.";
        }

        if (!rule.AllowedRoles.Contains(caller.Role))
        {
            return $"The {CallerRoleNames.Display(caller.Role)} role may not take the review action " +
                $"{action}.";
        }

        if (!rule.AllowedStatuses.Contains(onboardingCase.Status))
        {
            return $"{action} is not allowed while case {onboardingCase.Reference} is " +
                $"{onboardingCase.Status}.";
        }

        return null;
    }
}

/// <summary>One review action's effect, the roles that may take it, and the
/// case statuses it may act on.</summary>
public sealed record ReviewRule(string Action,
    CapabilityEffect Effect,
    IReadOnlyList<CallerRole> AllowedRoles,
    IReadOnlyList<OnboardingStatus> AllowedStatuses);
