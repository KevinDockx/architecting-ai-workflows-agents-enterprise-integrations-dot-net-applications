using System.Text.Json.Serialization;

namespace NorthglassOnboarding.Application.Analysis;

/// <summary>
/// The shape the application asks the model for. It is deliberately small and
/// explicit:
/// named fields only, every one of them optional, and every one of them a
/// string so the
/// application decides what counts as a valid number or date rather than the
/// model.
/// </summary>
public sealed class DocumentAnalysis
{
    /// <summary>SkillsProfile, StatementOfWork, InsuranceCertificate or
    /// Unknown.</summary>
    [JsonPropertyName(
        "documentType"
    )]
    public string? DocumentType { get; set; }

    [JsonPropertyName(
        "dailyRate"
    )]
    public string? DailyRate { get; set; }

    [JsonPropertyName(
        "startDate"
    )]
    public string? StartDate { get; set; }

    [JsonPropertyName(
        "endDate"
    )]
    public string? EndDate { get; set; }

    [JsonPropertyName(
        "statedRole"
    )]
    public string? StatedRole { get; set; }

    [JsonPropertyName(
        "insuranceExpiryDate"
    )]
    public string? InsuranceExpiryDate { get; set; }

    /// <summary>Contradictions the model noticed inside this one
    /// document.</summary>
    [JsonPropertyName(
        "inconsistencies"
    )]
    public string[]? Inconsistencies { get; set; }
}
