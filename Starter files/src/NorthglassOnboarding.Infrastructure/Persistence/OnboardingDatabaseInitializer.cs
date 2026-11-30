using Microsoft.EntityFrameworkCore;

namespace NorthglassOnboarding.Infrastructure.Persistence;

/// <summary>
/// Creates the SQLite file and its reference data on startup so the demo runs
/// straight after a clone, with no separate database step.
/// </summary>
public static class OnboardingDatabaseInitializer
{
    public static async Task InitializeAsync(OnboardingDbContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        await context.Database.EnsureCreatedAsync(cancellationToken);

        if (await context.Engagements.AnyAsync(cancellationToken))
        {
            return;
        }

        context.Engagements.AddRange(SeedData.CreateEngagements());
        await context.SaveChangesAsync(cancellationToken);
    }
}
