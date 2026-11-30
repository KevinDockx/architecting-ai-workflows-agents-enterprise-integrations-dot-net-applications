using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// One capability an agent selected during a coordinator run, in the order it
/// selected it, and
/// what the application did with the call. A refused call to something that was
/// never registered
/// is recorded here as well.
/// </summary>
public sealed class CoordinatorStep
{
    private const int MaximumDetailLength = 1000;

    private CoordinatorStep()
    {
    }

    internal CoordinatorStep(Guid coordinatorRunId,
        int sequence,
        string agent,
        string capability,
        CapabilityOutcome outcome,
        string detail,
        DateTimeOffset at)
    {
        Id = Guid.NewGuid();
        CoordinatorRunId = coordinatorRunId;
        Sequence = sequence;
        Agent = Guard.NotBlank(agent);

        var name = Guard.NotBlank(capability);
        Capability = name.Length <= 64 ? name : name[
            ..64
        ];

        Outcome = outcome;

        var trimmed = Guard.NotBlank(detail);
        Detail = trimmed.Length <= MaximumDetailLength ? trimmed : trimmed[
            ..MaximumDetailLength
        ];

        At = at;
    }

    public Guid Id { get; private set; }

    public Guid CoordinatorRunId { get; private set; }

    public int Sequence { get; private set; }

    /// <summary>Which agent selected it: the coordinator or the document
    /// specialist.</summary>
    public string Agent { get; private set; } = string.Empty;

    /// <summary>The name the agent asked for, registered or not.</summary>
    public string Capability { get; private set; } = string.Empty;

    public CapabilityOutcome Outcome { get; private set; }

    public string Detail { get; private set; } = string.Empty;

    public DateTimeOffset At { get; private set; }
}
