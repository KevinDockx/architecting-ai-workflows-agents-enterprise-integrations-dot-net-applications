using NorthglassOnboarding.Application.Analysis;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Coordination;

/// <summary>
/// What the document specialist hands back for one document. The values are the
/// ones the
/// application's own analysis capability validated; the observations are the
/// specialist's short
/// notes about that one document. Nothing about any other document, and no
/// transcript.
/// </summary>
public sealed record SpecialistResult(DocumentType DocumentType,
    string FileName,
    bool Analysed,
    IReadOnlyList<ProposedFact> Values,
    IReadOnlyList<string> Observations,
    string Detail);
