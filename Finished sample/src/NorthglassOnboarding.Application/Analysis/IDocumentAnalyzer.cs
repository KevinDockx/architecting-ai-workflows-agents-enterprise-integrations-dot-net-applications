using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Analysis;

/// <summary>
/// The application-level analysis boundary. The application knows that
/// something can
/// read a document and propose values; it does not know which model, which SDK,
/// or
/// which endpoint does it. That lives in the infrastructure project.
/// </summary>
public interface IDocumentAnalyzer
{
    Task<DocumentAnalysisOutcome> AnalyzeAsync(DocumentAnalysisRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>One document, on its own. The request never carries the whole
/// case.</summary>
public sealed record DocumentAnalysisRequest(Guid DocumentId,
    DocumentType SubmittedDocumentType,
    string FileName,
    string TextContent);

/// <summary>
/// What came back, with the provenance the case needs to record: which model
/// answered
/// and when. <see cref="Analysis"/> is null when the response could not be read
/// at all.
/// </summary>
public sealed record DocumentAnalysisOutcome(Guid DocumentId,
    string ModelId,
    DateTimeOffset ProducedAt,
    DocumentAnalysis? Analysis,
    string? FailureReason);
