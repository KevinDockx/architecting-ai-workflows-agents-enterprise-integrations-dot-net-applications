using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Infrastructure.Persistence;

/// <summary>
/// Engagements are reference data that staffing maintains elsewhere. The demo
/// ships with a fixed set so the application has something to validate against.
/// </summary>
public static class SeedData
{
    public static IReadOnlyList<Engagement> CreateEngagements() =>
    [
        new Engagement(engagementId: "ENG-4471",
            clientName: "Halden Rail",
            allowedRole: "Senior .NET Engineer",
            maximumRate: 900m,
            engagementEndDate: new DateOnly(2027,
                3,
                31),
            engagementOwner: "Priya Raman"),
        new Engagement(engagementId: "ENG-5120",
            clientName: "Vendel Energy",
            allowedRole: "Lead Data Engineer",
            maximumRate: 1050m,
            engagementEndDate: new DateOnly(2027,
                1,
                29),
            engagementOwner: "Tomas Leiter"),
        new Engagement(engagementId: "ENG-6033",
            clientName: "Marrow Health",
            allowedRole: "Cloud Security Specialist",
            maximumRate: 780m,
            engagementEndDate: new DateOnly(2026,
                12,
                18),
            engagementOwner: "Alice Verhoeven")
    ];
}
