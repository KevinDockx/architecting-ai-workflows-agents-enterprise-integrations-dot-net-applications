namespace NorthglassOnboarding.Application.Analysis;

/// <summary>
/// Thrown when document analysis cannot run at all: it is not configured, or
/// the model
/// endpoint could not be reached. This is not a finding about the case, so the
/// case is
/// flagged for attention rather than reviewed or rejected.
/// </summary>
public sealed class DocumentAnalysisUnavailableException : Exception
{
    public DocumentAnalysisUnavailableException(string message)
        : base(message)
    {
    }

    public DocumentAnalysisUnavailableException(string message,
        Exception innerException)
        : base(message,
            innerException)
    {
    }
}
