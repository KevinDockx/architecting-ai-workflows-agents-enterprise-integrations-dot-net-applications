using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Who owns each kind of exception. Routing is a business decision, so it lives
/// in one
/// readable table in code, never in a prompt or a model's recommendation. An
/// exception whose
/// rule has no route cannot be raised, so a new rule has to be routed before it
/// can fire.
/// </summary>
public static class ExceptionRouting
{
    public static IReadOnlyList<ExceptionRoute> Routes { get; } =
    [
        // Rule Owner A reviewer may resolve it with a reason
        new("DOC-REQUIRED",
            CallerRole.EngagementManager,
            Waivable: true),
        new("RATE-MAXIMUM",
            CallerRole.EngagementManager,
            Waivable: true),
        new("INSURANCE-COVERAGE",
            CallerRole.OperationsReviewer,
            Waivable: true),
        // Resolving this one is the human confirmation of cover: the reason
        // records what the certificate says.
        new("INSURANCE-UNCONFIRMED",
            CallerRole.OperationsReviewer,
            Waivable: true),
        new("SEGREGATION-OF-DUTIES",
            CallerRole.OperationsReviewer,
            Waivable: false),
        new("ALREADY-REGISTERED",
            CallerRole.FinanceApprover,
            Waivable: false),
        new(OnboardingCase.AnalysisUnavailableRuleId,
            CallerRole.OperationsReviewer,
            Waivable: false),
        new(OnboardingCase.ContractorHandoffFailedRuleId,
            CallerRole.OperationsReviewer,
            Waivable: false),
        new(OnboardingCase.ApprovalExpiredRuleId,
            CallerRole.OperationsReviewer,
            Waivable: false)
    ];

    public static ExceptionRoute RouteFor(string ruleId) =>
        Routes.FirstOrDefault(route => route.RuleId == ruleId)
        ?? throw new InvalidOperationException($"Exception rule '{ruleId}' has no owner in the routing " +
            $"table.");
}

/// <summary>
/// One row of the routing table. A waivable exception is resolved by a reviewer
/// recording a
/// reason. One that is not waivable can only end with the case rejected, or,
/// for the
/// NeedsAttention exceptions, with an explicit recovery action.
/// </summary>
public sealed record ExceptionRoute(string RuleId,
    CallerRole Owner,
    bool Waivable);
