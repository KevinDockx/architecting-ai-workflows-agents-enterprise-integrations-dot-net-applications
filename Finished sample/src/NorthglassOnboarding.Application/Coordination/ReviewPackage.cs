using System.ComponentModel;
using System.Text.Json.Serialization;

namespace NorthglassOnboarding.Application.Coordination;

/// <summary>
/// What the case-preparation coordinator hands back at the end of a run. It is
/// a proposal for
/// the application to validate, not a set of instructions. Like the document
/// analysis contract,
/// every field is a string, so the application decides what counts as a valid
/// field, document or
/// value rather than the model.
/// </summary>
public sealed class ReviewPackage
{
    [JsonPropertyName(
        "summary"
    )]
    [Description(
        (
            "Two or three sentences for the operations reviewer: what "
            + "was checked and what stands out."
        )
    )]
    public string? Summary { get; set; }

    [JsonPropertyName(
        "proposedFacts"
    )]
    [Description(
        (
            "Values a document specialist returned in this run, each "
            + "with the document it came from."
        )
    )]
    public List<PackageFact>? ProposedFacts { get; set; }

    [JsonPropertyName(
        "openQuestions"
    )]
    [Description(
        (
            "Questions the reviewer should answer before deciding. At "
            + "most 10 questions, each at most 500 characters."
        )
    )]
    public List<string>? OpenQuestions { get; set; }

    [JsonPropertyName(
        "humanReviewReason"
    )]
    [Description(
        (
            "Why a person should look at this case, in at most 500 "
            + "characters, or null when no review request is needed."
        )
    )]
    public string? HumanReviewReason { get; set; }
}

/// <summary>One proposed value in a review package, with the document it was
/// read from.</summary>
public sealed class PackageFact
{
    [JsonPropertyName(
        "field"
    )]
    [Description(
        (
            "One of DailyRate, StartDate, EndDate, StatedRole, "
            + "InsuranceExpiryDate, DetectedDocumentType, "
            + "ObservedInconsistency."
        )
    )]
    public string? Field { get; set; }

    [JsonPropertyName(
        "value"
    )]
    [Description(
        "The value exactly as the document specialist returned it."
    )]
    public string? Value { get; set; }

    [JsonPropertyName(
        "sourceDocument"
    )]
    [Description(
        "SkillsProfile, StatementOfWork or InsuranceCertificate."
    )]
    public string? SourceDocument { get; set; }
}
