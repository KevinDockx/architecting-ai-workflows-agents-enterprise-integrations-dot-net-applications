namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>
/// The names on the model-callable surface. Each one is named for what the
/// caller needs,
/// not for the table it happens to read. Anything not listed here cannot be
/// selected.
/// </summary>
public static class CapabilityNames
{
    public const string GetEngagementRequirements = nameof(GetEngagementRequirements);

    public const string FindExistingContractor = nameof(FindExistingContractor);

    public const string AnalyzeSupportingDocument = nameof(AnalyzeSupportingDocument);

    public const string RecordAnalysisProposal = nameof(RecordAnalysisProposal);

    public const string RequestHumanReview = nameof(RequestHumanReview);
}
