namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>How a role reads in a sentence, such as a refusal a person or a
/// model will see.</summary>
public static class CallerRoleNames
{
    public static string Display(CallerRole role) => role switch
    {
        CallerRole.EngagementManager => "engagement manager",
        CallerRole.OperationsReviewer => "operations reviewer",
        CallerRole.FinanceApprover => "finance approver",
        CallerRole.OperationsLead => "operations lead",
        CallerRole.CasePreparationAgent => "case-preparation agent",
        _ => role.ToString()
    };
}
