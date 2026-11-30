using System.Diagnostics.CodeAnalysis;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>
/// Who may use each capability, and on which cases. This is the authority
/// boundary. It
/// is checked in code on every call, against the caller the host supplied and
/// the case
/// as it is stored, never against anything a prompt says. A capability without
/// a rule is
/// refused, so adding one to the surface without deciding its authority does
/// not work.
/// </summary>
public static class CapabilityPolicy
{
    private static readonly CallerRole[] AnyOnboardingRole =
        [CallerRole.EngagementManager, CallerRole.OperationsReviewer, CallerRole
            .FinanceApprover];

    // The case-preparation agent gets exactly what preparing a review package
    // needs: the reads,
    // proposing candidate facts, and asking a person to review. It holds no
    // other authority.
    private const CallerRole Agent = CallerRole.CasePreparationAgent;

    private static readonly OnboardingStatus[] AnyStatus = Enum
        .GetValues<OnboardingStatus>();

    private static readonly OnboardingStatus[] OpenCase =
    [
        OnboardingStatus.Submitted,
        OnboardingStatus.Analyzing,
        OnboardingStatus.NeedsReview,
        OnboardingStatus.NeedsAttention
    ];

    public static IReadOnlyList<CapabilityRule> Rules { get; } =
    [
        new(CapabilityNames.GetEngagementRequirements,
            CapabilityEffect.Read,
            [.. AnyOnboardingRole, Agent],
            AnyStatus),
        new(CapabilityNames.FindExistingContractor,
            CapabilityEffect.Read,
            [.. AnyOnboardingRole, Agent],
            AnyStatus),
        new(CapabilityNames.AnalyzeSupportingDocument,
            CapabilityEffect.Read,
            [CallerRole.OperationsReviewer, Agent],
            OpenCase),
        new(CapabilityNames.RecordAnalysisProposal,
            CapabilityEffect.Propose,
            [CallerRole.OperationsReviewer, Agent],
            [OnboardingStatus.Analyzing, OnboardingStatus.NeedsReview]),
        new(CapabilityNames.RequestHumanReview,
            CapabilityEffect.Request,
            [CallerRole.OperationsReviewer, CallerRole.EngagementManager,
                Agent],
            OpenCase)
    ];

    public static CapabilityRule? RuleFor(string capability) =>
        Rules.FirstOrDefault(rule => rule.Capability == capability);

    public static bool IsAllowed(string capability,
        [NotNullWhen(
            true
        )] Caller? caller,
        OnboardingCase onboardingCase,
        [NotNullWhen(
            false
        )] out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(onboardingCase);

        refusal = Check(capability,
            caller,
            onboardingCase);
        return refusal is null && caller is not null;
    }

    private static string? Check(string capability,
        Caller? caller,
        OnboardingCase onboardingCase)
    {
        if (RuleFor(capability) is not { } rule)
        {
            return $"{capability} is not a registered capability.";
        }

        if (caller is null)
        {
            return $"No caller was identified, so {capability} was refused.";
        }

        if (!rule.AllowedRoles.Contains(caller.Role))
        {
            return $"The {CallerRoleNames.Display(caller.Role)} role may not use {capability}.";
        }

        if (!rule.AllowedStatuses.Contains(onboardingCase.Status))
        {
            return $"{capability} is not allowed while case {onboardingCase.Reference} is " +
                $"{onboardingCase.Status}.";
        }

        return null;
    }
}

/// <summary>One capability's effect, the roles that may call it, and the case
/// statuses it may act on.</summary>
public sealed record CapabilityRule(string Capability,
    CapabilityEffect Effect,
    IReadOnlyList<CallerRole> AllowedRoles,
    IReadOnlyList<OnboardingStatus> AllowedStatuses);
