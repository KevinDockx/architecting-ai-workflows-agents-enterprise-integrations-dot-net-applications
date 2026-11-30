using Microsoft.EntityFrameworkCore;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Infrastructure.Persistence;

internal sealed class OnboardingCaseRepository(OnboardingDbContext context) : IOnboardingCaseRepository
{
    public async Task<IReadOnlyList<OnboardingCase>> ListAsync(CancellationToken cancellationToken =
        default) =>
        await context.OnboardingCases
            .AsNoTracking()
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<OnboardingCase?> FindAsync(Guid id,
        CancellationToken cancellationToken = default) =>
        await context.OnboardingCases
            .Include(c => c.Documents)
            .Include(c => c.Decisions)
            .FirstOrDefaultAsync(c => c.Id == id,
                cancellationToken);

    public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
        context.OnboardingCases.CountAsync(cancellationToken);

    public void Add(OnboardingCase onboardingCase) => context.OnboardingCases.Add(onboardingCase);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        context.SaveChangesAsync(cancellationToken);
}
