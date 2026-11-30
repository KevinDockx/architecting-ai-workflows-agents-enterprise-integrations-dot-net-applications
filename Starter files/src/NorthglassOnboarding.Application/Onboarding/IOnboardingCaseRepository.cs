namespace NorthglassOnboarding.Application.Onboarding;

public interface IOnboardingCaseRepository
{
    Task<IReadOnlyList<OnboardingCase>> ListAsync(CancellationToken cancellationToken = default);

    Task<OnboardingCase?> FindAsync(Guid id,
        CancellationToken cancellationToken = default);

    Task<int> CountAsync(CancellationToken cancellationToken = default);

    void Add(OnboardingCase onboardingCase);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
