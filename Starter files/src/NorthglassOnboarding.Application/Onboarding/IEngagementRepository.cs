namespace NorthglassOnboarding.Application.Onboarding;

public interface IEngagementRepository
{
    Task<IReadOnlyList<Engagement>> ListAsync(CancellationToken cancellationToken = default);

    Task<Engagement?> FindAsync(string engagementId,
        CancellationToken cancellationToken = default);
}
