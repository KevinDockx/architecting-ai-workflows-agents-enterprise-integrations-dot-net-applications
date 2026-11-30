using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Reviewers;
using NorthglassOnboarding.Infrastructure;
using NorthglassOnboarding.Infrastructure.Approvals;
using NorthglassOnboarding.Infrastructure.Contractors;
using NorthglassOnboarding.Infrastructure.Reviewers;

namespace NorthglassOnboarding.Tests;

public class IntegrationBoundaryTests
{
    [Fact]
    public async Task
        TheApprovalAndReviewerSimulators_AreRegisteredAndResolvable()
    {
        await using var provider = new ServiceCollection()
            .AddOnboardingInfrastructure("Data Source=:memory:")
            .BuildServiceProvider();

        var directory = provider.GetRequiredService<IReviewerDirectory>();
        var gateway = provider.GetRequiredService<IApprovalGateway>();

        Assert.IsType<LocalReviewerDirectory>(directory);
        Assert.IsType<LocalApprovalGateway>(gateway);

        var approver = await directory.FindForRoleAsync(CallerRole.FinanceApprover);
        Assert.NotNull(approver);
        Assert.Equal("Lena Brandt (finance)",
            approver.DisplayName);

        var reference = await gateway.RequestApprovalAsync(new ApprovalRequest(Guid.NewGuid(),
            3,
            "ONB-2026-0001",
            approver.DisplayName,
            approver.Email,
            "Approve the onboarding."));
        Assert.Equal("APR-0001",
            reference.ExternalReference);

        // The Simulators page and the handoff share one contractor registry
        // simulator, and one approval platform simulator.
        Assert.Same(provider.GetRequiredService<LocalContractorRegistry>(),
            provider.GetRequiredService<IContractorRegistry>());
        Assert.Same(provider.GetRequiredService<LocalApprovalGateway>(),
            gateway);
    }

    [Fact]
    public void OnlyTheApprovalRequester_DependsOnTheApprovalGateway()
    {
        Assembly[] assemblies = [typeof(OnboardingCaseService).Assembly,
            typeof(DependencyInjection).Assembly];

        var dependents = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type != typeof(LocalApprovalGateway))
            .Where(type => type
                .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags
                        .Instance)
                .SelectMany(constructor => constructor.GetParameters())
                .Any(parameter => parameter.ParameterType
                        == typeof(IApprovalGateway)
                    || parameter.ParameterType == typeof(Lazy<IApprovalGateway>)))
            .Select(type => type.FullName);

        // Requesting an approval goes through one place, which records the
        // reference it gets back.
        Assert.Equal([typeof(ApprovalRequester).FullName],
            dependents);
    }
}
