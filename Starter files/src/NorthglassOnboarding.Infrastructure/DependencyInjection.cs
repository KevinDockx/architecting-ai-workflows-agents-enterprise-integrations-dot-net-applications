using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Infrastructure.Persistence;

namespace NorthglassOnboarding.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddOnboardingInfrastructure(this IServiceCollection services,
        string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContext<OnboardingDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IOnboardingCaseRepository,
            OnboardingCaseRepository>();
        services.AddScoped<IEngagementRepository, EngagementRepository>();

        return services;
    }

    public static async Task InitializeOnboardingDatabaseAsync(this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider
            .GetRequiredService<OnboardingDbContext>();
        await OnboardingDatabaseInitializer.InitializeAsync(context,
            cancellationToken);
    }
}
