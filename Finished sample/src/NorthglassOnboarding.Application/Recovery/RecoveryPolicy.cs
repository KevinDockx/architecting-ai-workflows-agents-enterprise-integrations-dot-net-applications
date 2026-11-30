using System.Diagnostics.CodeAnalysis;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Recovery;

/// <summary>
/// Who may take each recovery action, and for which kind of NeedsAttention.
/// Like
/// <see cref="CapabilityPolicy"/>, it is checked in code against the caller the
/// host supplied
/// and the case as it is stored, and an action without a rule is refused.
/// </summary>
public static class RecoveryPolicy
{
    public static IReadOnlyList<RecoveryRule> Rules { get; } =
    [
        new(RecoveryActionType.ReviewManually,
            [CallerRole.OperationsReviewer],
            AttentionReason.AnalysisUnavailable),
        new(RecoveryActionType.RetryHandoff,
            [CallerRole.OperationsReviewer],
            AttentionReason.HandoffFailed),
        new(RecoveryActionType.RequestApprovalAgain,
            [CallerRole.OperationsReviewer],
            AttentionReason.ApprovalExpired),
        new(RecoveryActionType.Reject,
            [CallerRole.OperationsReviewer],
            RequiredReason: null)
    ];

    public static RecoveryRule? RuleFor(RecoveryActionType action) =>
        Rules.FirstOrDefault(rule => rule.Action == action);

    public static bool IsAllowed(RecoveryActionType action,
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

    private static string? Check(RecoveryActionType action,
        Caller? caller,
        OnboardingCase onboardingCase)
    {
        if (RuleFor(action) is not { } rule)
        {
            return $"{action} has no recovery rule.";
        }

        if (caller is null)
        {
            return $"No caller was identified, so {action} was refused.";
        }

        if (!rule.AllowedRoles.Contains(caller.Role))
        {
            return $"The {CallerRoleNames.Display(caller.Role)} role may not take the recovery action " +
                $"{action}.";
        }

        if (onboardingCase.Status != OnboardingStatus.NeedsAttention)
        {
            return $"{action} is a recovery action, and case {onboardingCase.Reference} is " +
                $"{onboardingCase.Status}, not NeedsAttention.";
        }

        if (rule.RequiredReason is { } required && onboardingCase
            .AttentionReason != required)
        {
            return $"{action} recovers from {required}, but case {onboardingCase.Reference} needs " +
                $"attention because of {onboardingCase.AttentionReason}.";
        }

        return null;
    }
}

/// <summary>One recovery action, the roles that may take it, and the
/// NeedsAttention category it applies to. Null means any.</summary>
public sealed record RecoveryRule(RecoveryActionType Action,
    IReadOnlyList<CallerRole> AllowedRoles,
    AttentionReason? RequiredReason);
