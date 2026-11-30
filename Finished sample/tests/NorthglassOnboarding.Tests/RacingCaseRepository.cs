using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// The real repository, with one hook that runs just before the first save, or
/// before each of the
/// first <c>races</c> saves. A test uses it to let another writer commit at
/// exactly the moment a
/// service has decided but not yet saved, once or again and again. <see
/// cref="RaceNext"/> starts the
/// races later, at the moment the test chooses.
/// </summary>
internal sealed class RacingCaseRepository(IOnboardingCaseRepository inner,
    Func<Task> otherWriter,
    int races = 1) : IOnboardingCaseRepository
{
    private int _racesLeft = races;

    /// <summary>How many times the service tried to save.</summary>
    public int SaveAttempts { get; private set; }

    /// <summary>Lets the other writer win the next <paramref name="saves"/>
    /// saves.</summary>
    public void RaceNext(int saves) => _racesLeft = saves;

    public Task<IReadOnlyList<OnboardingCase>> ListAsync(CancellationToken cancellationToken = default) =>
        inner.ListAsync(cancellationToken);

    public Task<OnboardingCase?> FindAsync(Guid id,
        CancellationToken cancellationToken = default) =>
        inner.FindAsync(id,
            cancellationToken);

    public Task<OnboardingCase?> FindByApprovalReferenceAsync(string externalReference,
        CancellationToken cancellationToken = default) =>
        inner.FindByApprovalReferenceAsync(externalReference,
            cancellationToken);

    public Task<IReadOnlyList<Guid>> ListIdsByStatusAsync(OnboardingStatus status,
        CancellationToken cancellationToken = default) =>
        inner.ListIdsByStatusAsync(status,
            cancellationToken);

    public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
        inner.CountAsync(cancellationToken);

    public Task<IReadOnlyList<PendingCoordinatorRun>>
        ListRunningCoordinatorRunsAsync(CancellationToken cancellationToken = default) =>
        inner.ListRunningCoordinatorRunsAsync(cancellationToken);

    public void Add(OnboardingCase onboardingCase) => inner.Add(onboardingCase);

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveAttempts++;

        if (_racesLeft > 0)
        {
            _racesLeft--;
            await otherWriter();
        }

        await inner.SaveChangesAsync(cancellationToken);
    }
}