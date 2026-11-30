using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Coordination;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;
using NorthglassOnboarding.Application.Reviewers;
using NorthglassOnboarding.Infrastructure.Analysis;
using NorthglassOnboarding.Infrastructure.Approvals;
using NorthglassOnboarding.Infrastructure.Capabilities;
using NorthglassOnboarding.Infrastructure.Contractors;
using NorthglassOnboarding.Infrastructure.Coordination;
using NorthglassOnboarding.Infrastructure.Persistence;
using NorthglassOnboarding.Infrastructure.Reviewers;

namespace NorthglassOnboarding.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddOnboardingInfrastructure(this IServiceCollection services,
        string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContext<OnboardingDbContext>(options => options.UseSqlite(connectionString,
            // A case loads eleven child collections at once, which a single
            // join would make
            // needlessly expensive.
            sqlite => sqlite.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));
        services.AddScoped<IOnboardingCaseRepository,
            OnboardingCaseRepository>();
        services.AddScoped<IEngagementRepository, EngagementRepository>();

        // Same scoped context as the case repository, so a case change and its
        // message share one SaveChanges.
        services.AddScoped<IOutbox, OutboxRepository>();

        services.TryAddSingleton(TimeProvider.System);

        // Systems other teams own. Locally each one is a simulator kept in
        // memory.
        services.AddSingleton<LocalContractorRegistry>();
        services.AddSingleton<IContractorRegistry>(provider => provider
            .GetRequiredService<LocalContractorRegistry>());
        services.AddSingleton<LocalApprovalGateway>();
        services.AddSingleton<IApprovalGateway>(provider => provider
            .GetRequiredService<LocalApprovalGateway>());
        services.AddSingleton<IReviewerDirectory, LocalReviewerDirectory>();

        return services;
    }

    /// <summary>
    /// Wires the model boundary. The chat client is built the first time an
    /// analysis
    /// actually runs, so the application still starts with no Foundry settings
    /// present
    /// and the manual pages keep working.
    /// </summary>
    public static IServiceCollection AddOnboardingDocumentAnalysis(this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<FoundryOptions>(configuration.GetSection(FoundryOptions.SectionName));

        // Function invocation sits in the pipeline, so when a model asks for a
        // tool the
        // client calls it and sends the result back. It only ever calls the
        // tools a request
        // was given, and a request that passes none behaves exactly as before.
        // A call to any
        // other function comes back to the caller unexecuted, so it can be
        // refused and recorded.
        services.AddChatClient(provider =>
                FoundryChatClientFactory.Create(provider.GetRequiredService<IOptions<FoundryOptions>>()
                        .Value))
            .UseFunctionInvocation(configure: ModelPipeline.ConfigureFunctionInvocation);

        services.AddSingleton<IDocumentAnalyzer, ModelDocumentAnalyzer>();
        services.AddScoped(provider => new Lazy<IDocumentAnalyzer>(provider
            .GetRequiredService<IDocumentAnalyzer>));

        return services;
    }

    /// <summary>
    /// Wires the case-preparation coordinator: two Agent Framework agents on
    /// the same chat
    /// client as document analysis. Like analysis, it needs Foundry settings
    /// only once a run
    /// actually starts.
    /// </summary>
    public static IServiceCollection AddOnboardingCasePreparation(this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<CoordinatorOptions>(configuration.GetSection(CoordinatorOptions.SectionName));
        services.AddSingleton<AgentJsonSchemaSupport>();
        services.AddScoped<ICasePreparationCoordinator,
            AgentCasePreparationCoordinator>();
        services.AddScoped(provider => new Lazy<ICasePreparationCoordinator>(provider
            .GetRequiredService<ICasePreparationCoordinator>));

        return services;
    }

    /// <summary>
    /// Wires the model-callable capability surface. The capabilities
    /// themselves, and the
    /// caller they run for, are registered by the host.
    /// </summary>
    public static IServiceCollection AddOnboardingCapabilitySurface(this IServiceCollection services)
    {
        services.AddScoped<OnboardingCapabilityRegistry>();
        services.AddScoped<ICapabilitySurface>(provider => provider
                .GetRequiredService<OnboardingCapabilityRegistry>());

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
