namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Read-only reference data owned by the staffing side of the business.
/// An onboarding case points at an engagement by identifier; it never changes
/// one.
/// </summary>
public sealed class Engagement
{
    private Engagement()
    {
    }

    public Engagement(string engagementId,
        string clientName,
        string allowedRole,
        decimal maximumRate,
        DateOnly engagementEndDate,
        string engagementOwner)
    {
        EngagementId = Guard.NotBlank(engagementId);
        ClientName = Guard.NotBlank(clientName);
        AllowedRole = Guard.NotBlank(allowedRole);
        MaximumRate = Guard.Positive(maximumRate);
        EngagementEndDate = engagementEndDate;
        EngagementOwner = Guard.NotBlank(engagementOwner);
    }

    public string EngagementId { get; private set; } = string.Empty;

    public string ClientName { get; private set; } = string.Empty;

    public string AllowedRole { get; private set; } = string.Empty;

    public decimal MaximumRate { get; private set; }

    public DateOnly EngagementEndDate { get; private set; }

    public string EngagementOwner { get; private set; } = string.Empty;
}
