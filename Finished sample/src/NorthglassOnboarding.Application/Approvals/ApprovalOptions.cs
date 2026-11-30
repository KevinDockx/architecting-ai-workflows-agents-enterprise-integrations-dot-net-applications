using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Approvals;

/// <summary>
/// The business decisions about approvals: when finance has to approve, and how
/// long an
/// approval may wait before a reminder, an escalation, and expiry. They are
/// configuration
/// rather than code because the business sets them. Bound from the "Approvals"
/// section.
/// </summary>
public sealed class ApprovalOptions
{
    public const string SectionName = "Approvals";

    /// <summary>Finance approval is required when the agreed daily rate exceeds
    /// this.</summary>
    public decimal FinanceRateThreshold { get; set; } = 800m;

    public TimeSpan ReminderAfter { get; set; } = TimeSpan.FromDays(1);

    public TimeSpan EscalateAfter { get; set; } = TimeSpan.FromDays(2);

    public TimeSpan ExpireAfter { get; set; } = TimeSpan.FromDays(5);

    public ApprovalDeadlines Deadlines => new(ReminderAfter,
        EscalateAfter,
        ExpireAfter);

    /// <summary>Fails at startup rather than letting an approval escalate
    /// before it is reminded.</summary>
    public ApprovalOptions Validate()
    {
        if (FinanceRateThreshold <= 0m)
        {
            throw new
                InvalidOperationException("Approvals:FinanceRateThreshold must be greater than zero.");
        }

        if (ReminderAfter <= TimeSpan.Zero || EscalateAfter <= ReminderAfter
            || ExpireAfter <= EscalateAfter)
        {
            throw new InvalidOperationException((
                    "Approvals:ReminderAfter, Approvals:EscalateAfter "
                    + "and Approvals:ExpireAfter must be positive and in "
                    + "that order. "
                ) +
                $"They are {ReminderAfter}, {EscalateAfter} and {ExpireAfter}.");
        }

        return this;
    }
}
