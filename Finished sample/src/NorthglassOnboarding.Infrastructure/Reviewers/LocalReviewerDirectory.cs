using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Reviewers;

namespace NorthglassOnboarding.Infrastructure.Reviewers;

/// <summary>
/// A local simulator for the organization's directory. It knows the people in
/// the onboarding
/// process, the owners of the seeded engagements, and the operations lead
/// overdue approvals
/// are escalated to, with the role each one holds.
/// </summary>
internal sealed class LocalReviewerDirectory : IReviewerDirectory
{
    private static readonly IReadOnlyList<DirectoryPerson> People =
    [
        new("Dana Okafor (operations)",
            "dana.okafor@northglass.example",
            CallerRole.OperationsReviewer),
        new("Marek Hollands (engagement manager)",
            "marek.hollands@northglass.example",
            CallerRole.EngagementManager),
        new("Lena Brandt (finance)",
            "lena.brandt@northglass.example",
            CallerRole.FinanceApprover),
        new("Ruth Calloway (operations lead)",
            "ruth.calloway@northglass.example",
            CallerRole.OperationsLead),

        // Engagement owners. They approve onboarding onto their own
        // engagements.
        new("Priya Raman (engagement owner)",
            "priya.raman@northglass.example",
            CallerRole.EngagementManager),
        new("Tomas Leiter (engagement owner)",
            "tomas.leiter@northglass.example",
            CallerRole.EngagementManager),
        new("Alice Verhoeven (engagement owner)",
            "alice.verhoeven@northglass.example",
            CallerRole.EngagementManager)
    ];

    public Task<DirectoryPerson?> FindForRoleAsync(CallerRole role,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(People.FirstOrDefault(person => person.Role == role));

    public Task<DirectoryPerson?> FindByNameAsync(string name,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(People.FirstOrDefault(person => PersonNames.IsSamePerson(person.DisplayName,
            name)));
}
