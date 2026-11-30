using NorthglassOnboarding.Application.Coordination;

namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// One document handed to the document specialist and the structured result it
/// handed back.
/// This is what passes between the specialists: named values and short
/// observations, never
/// the conversation that produced them.
/// </summary>
public sealed class SpecialistHandoff
{
    private SpecialistHandoff()
    {
    }

    internal SpecialistHandoff(Guid coordinatorRunId,
        int sequence,
        SpecialistResult result,
        DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(result);

        Id = Guid.NewGuid();
        CoordinatorRunId = coordinatorRunId;
        Sequence = sequence;
        DocumentType = result.DocumentType;
        Result = result;
        At = at;
    }

    public Guid Id { get; private set; }

    public Guid CoordinatorRunId { get; private set; }

    public int Sequence { get; private set; }

    public DocumentType DocumentType { get; private set; }

    public SpecialistResult Result { get; private set; } = default!;

    public DateTimeOffset At { get; private set; }
}
