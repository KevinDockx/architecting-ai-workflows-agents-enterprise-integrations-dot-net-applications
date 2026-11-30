using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Application.Reviewers;

// Production: Microsoft Graph v1.0, reading people and group membership from
// the organization's directory.
/// <summary>
/// Finds the person who holds a role in the onboarding process. The directory
/// owns who people
/// are; the application decides which role a step needs.
/// </summary>
public interface IReviewerDirectory
{
    Task<DirectoryPerson?> FindForRoleAsync(CallerRole role,
        CancellationToken cancellationToken = default);

    /// <summary>Finds a named person, such as an engagement owner. The role
    /// suffix in a name is ignored.</summary>
    Task<DirectoryPerson?> FindByNameAsync(string name,
        CancellationToken cancellationToken = default);
}

/// <summary>A person as the directory describes them.</summary>
public sealed record DirectoryPerson(string DisplayName,
    string Email,
    CallerRole Role);
