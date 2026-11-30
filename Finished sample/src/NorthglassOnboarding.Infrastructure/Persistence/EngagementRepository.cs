using Microsoft.EntityFrameworkCore;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Infrastructure.Persistence;

internal sealed class EngagementRepository(OnboardingDbContext context) : IEngagementRepository
{
    public async Task<IReadOnlyList<Engagement>> ListAsync(CancellationToken cancellationToken = default) =>
        await context.Engagements
            .AsNoTracking()
            .OrderBy(e => e.EngagementId)
            .ToListAsync(cancellationToken);

    public Task<Engagement?> FindAsync(string engagementId,
        CancellationToken cancellationToken = default) =>
        context.Engagements
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.EngagementId == engagementId,
                cancellationToken);
}
