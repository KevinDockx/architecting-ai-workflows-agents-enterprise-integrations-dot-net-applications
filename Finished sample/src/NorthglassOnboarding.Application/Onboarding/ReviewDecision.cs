namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// One recorded decision in the history of an onboarding case. Every decision
/// names the person who made it, which is what keeps the case auditable.
/// </summary>
public sealed class ReviewDecision
{
    private ReviewDecision()
    {
    }

    internal ReviewDecision(Guid onboardingCaseId,
        DecisionType decisionType,
        DecisionOutcome outcome,
        string decidedBy,
        DateTimeOffset decidedAt,
        string? notes)
    {
        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        DecisionType = decisionType;
        Outcome = outcome;
        DecidedBy = Guard.NotBlank(decidedBy);
        DecidedAt = decidedAt;
        Notes = notes;
    }

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    public DecisionType DecisionType { get; private set; }

    public DecisionOutcome Outcome { get; private set; }

    public string DecidedBy { get; private set; } = string.Empty;

    public DateTimeOffset DecidedAt { get; private set; }

    public string? Notes { get; private set; }
}
