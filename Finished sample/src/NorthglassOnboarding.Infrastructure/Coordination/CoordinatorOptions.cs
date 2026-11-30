namespace NorthglassOnboarding.Infrastructure.Coordination;

/// <summary>Settings for the case-preparation coordinator, from the
/// "Coordinator" configuration section.</summary>
public sealed class CoordinatorOptions
{
    public const string SectionName = "Coordinator";

    /// <summary>
    /// Whether the agents' instructions include the guidance not to approve,
    /// change agreed values
    /// or create contractors. Switch it off to show that the application
    /// boundary, not the
    /// prompt, is what holds.
    /// </summary>
    public bool IncludeGuardrailInstructions { get; set; } = true;
}
