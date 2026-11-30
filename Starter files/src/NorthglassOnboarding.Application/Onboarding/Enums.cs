namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// The lifecycle of an onboarding case. The manual baseline only ever uses
/// Submitted, NeedsReview, Completed and Rejected. The remaining values exist
/// because later stages of the process will need them.
/// </summary>
public enum OnboardingStatus
{
    Submitted,
    Analyzing,
    NeedsReview,
    AwaitingApproval,
    Provisioning,
    Completed,
    Rejected,
    NeedsAttention
}

public enum DocumentType
{
    SkillsProfile,
    StatementOfWork,
    InsuranceCertificate,
    Unknown
}

public enum DecisionType
{
    Review,
    EngagementApproval,
    FinanceApproval
}

public enum DecisionOutcome
{
    Pending,
    Accepted,
    Rejected
}
