namespace NorthglassOnboarding.Application.Onboarding;

public interface IOnboardingCaseRepository
{
    Task<IReadOnlyList<OnboardingCase>> ListAsync(CancellationToken cancellationToken = default);

    Task<OnboardingCase?> FindAsync(Guid id,
        CancellationToken cancellationToken = default);

    /// <summary>The case that requested the approval with this external
    /// reference, if any.</summary>
    Task<OnboardingCase?> FindByApprovalReferenceAsync(string externalReference,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> ListIdsByStatusAsync(OnboardingStatus status,
        CancellationToken cancellationToken = default);

    Task<int> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>Coordinator runs that have not finished, oldest
    /// first.</summary>
    Task<IReadOnlyList<PendingCoordinatorRun>> ListRunningCoordinatorRunsAsync(CancellationToken
        cancellationToken = default);

    void Add(OnboardingCase onboardingCase);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>A coordinator run waiting for, or in, the background
/// service.</summary>
public sealed record PendingCoordinatorRun(Guid CaseId,
    Guid RunId,
    DateTimeOffset StartedAt);
