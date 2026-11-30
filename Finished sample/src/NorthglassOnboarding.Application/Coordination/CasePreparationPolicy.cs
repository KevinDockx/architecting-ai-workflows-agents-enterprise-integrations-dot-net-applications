using System.Diagnostics.CodeAnalysis;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Coordination;

/// <summary>
/// Who may start and stop the case-preparation coordinator, on which cases, and
/// the identities
/// its agents act under. The agents are not people, so they get their own role,
/// and each name
/// says which reviewer it is acting for.
/// </summary>
public static class CasePreparationPolicy
{
    public const string CoordinatorAgent = "Case-preparation coordinator";

    public const string DocumentSpecialistAgent = "Document specialist";

    /// <summary>The name a start of the coordinator is recorded under in the
    /// capability log, allowed or refused.</summary>
    public const string StartAction = "PrepareWithCoordinator";

    /// <summary>The name a refused cancel of a coordinator run is recorded
    /// under in the capability log.</summary>
    public const string CancelAction = "CancelCoordinatorRun";

    /// <summary>Only the operations reviewer starts or cancels a run. The
    /// deterministic analysis stays the default path.</summary>
    public static IReadOnlyList<CallerRole> StartingRoles { get; } = [CallerRole
        .OperationsReviewer];

    /// <summary>A package can only be applied as proposals on a case in review,
    /// so that is where a run may start.</summary>
    public static OnboardingStatus StartingStatus => OnboardingStatus
        .NeedsReview;

    public static bool MayStart(Caller? caller) => caller is not null && StartingRoles.Contains(caller
        .Role);

    public static Caller CoordinatorActingFor(string reviewer) =>
        new($"{CoordinatorAgent} (started by {reviewer})",
            CallerRole.CasePreparationAgent);

    public static Caller DocumentSpecialistActingFor(string reviewer) =>
        new($"{DocumentSpecialistAgent} (started by {reviewer})",
            CallerRole.CasePreparationAgent);

    public static bool CanStart([NotNullWhen(
            true
        )] Caller? caller,
        OnboardingCase onboardingCase,
        [NotNullWhen(
            false
        )] out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(onboardingCase);

        refusal = CheckCaller(caller,
            "start")
            ?? (onboardingCase.Status != StartingStatus
                ? $"The coordinator prepares a review package for a case in {StartingStatus}, and case " +
                    $"{onboardingCase.Reference} is {onboardingCase.Status}."
                : onboardingCase.ActiveCoordinatorRun is { } running
                    ? $"A coordinator run started by {running.StartedBy} is still running on case " +
                        $"{onboardingCase.Reference}."
                    : null);

        return refusal is null && caller is not null;
    }

    public static bool CanCancel([NotNullWhen(
            true
        )] Caller? caller,
        [NotNullWhen(
            false
        )] out string? refusal)
    {
        refusal = CheckCaller(caller,
            "cancel");
        return refusal is null && caller is not null;
    }

    private static string? CheckCaller(Caller? caller,
        string action) =>
        caller is null
            ? $"No caller was identified, so the coordinator run was not " +
                $"{(action == "start" ? "started" : "cancelled")}."
            : MayStart(caller)
                ? null
                : $"The {CallerRoleNames.Display(caller.Role)} role may not {action} the " +
                    $"case-preparation coordinator.";
}
