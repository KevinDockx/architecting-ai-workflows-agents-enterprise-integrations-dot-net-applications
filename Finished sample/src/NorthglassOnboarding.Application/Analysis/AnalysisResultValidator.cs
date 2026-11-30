using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Application.Analysis;

/// <summary>
/// Decides whether an analysis result can be used. Shape first: did anything
/// come back,
/// and does it name a document type? Then plausibility: is every value present
/// actually
/// a number or a date this application can work with? A result that fails
/// either check
/// is rejected whole. Nothing is half-applied and nothing is guessed.
/// </summary>
public static class AnalysisResultValidator
{
    private const decimal MaximumPlausibleRate = 100_000m;
    private const string DateFormat = "yyyy-MM-dd";

    private static readonly DateOnly EarliestPlausibleDate = new(2000,
        1,
        1);
    private static readonly DateOnly LatestPlausibleDate = new(2100,
        12,
        31);

    public static AnalysisValidation Validate(DocumentAnalysisOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (outcome.FailureReason is { } transportFailure)
        {
            return AnalysisValidation.Rejected(transportFailure);
        }

        if (outcome.Analysis is not { } analysis)
        {
            return AnalysisValidation.Rejected("The model returned no analysis.");
        }

        if (string.IsNullOrWhiteSpace(analysis.DocumentType))
        {
            return AnalysisValidation.Rejected("The analysis result did not name a document type.");
        }

        if (!TryParseDocumentType(analysis.DocumentType,
            out var documentType))
        {
            return AnalysisValidation.Rejected($"The analysis result named an unknown document type '" +
                $"{analysis.DocumentType.Trim()}'.");
        }

        var facts = new List<ProposedFact>
        {
            new(CandidateFactType.DetectedDocumentType,
                documentType.ToString())
        };

        var extractedValues = 0;

        if (HasValue(analysis.DailyRate))
        {
            if (!TryParseRate(analysis.DailyRate!,
                out var rate))
            {
                return AnalysisValidation.Rejected($"The proposed daily rate '" +
                    $"{analysis.DailyRate!.Trim()}' is not a plausible rate.");
            }

            facts.Add(new ProposedFact(CandidateFactType.DailyRate,
                rate.ToString("0.##",
                    CultureInfo.InvariantCulture)));
            extractedValues++;
        }

        foreach (var (factType, raw) in DateFields(analysis))
        {
            if (!HasValue(raw))
            {
                continue;
            }

            if (!TryParseDate(raw!,
                out var date))
            {
                return AnalysisValidation.Rejected($"The proposed {Describe(factType)} '{raw!.Trim()}' " +
                    $"is not a plausible date in {DateFormat} form.");
            }

            facts.Add(new ProposedFact(factType,
                date.ToString(DateFormat,
                    CultureInfo.InvariantCulture)));
            extractedValues++;
        }

        if (HasValue(analysis.StatedRole))
        {
            var role = analysis.StatedRole!.Trim();
            if (role.Length > 200)
            {
                return AnalysisValidation.Rejected((
                        "The proposed role is longer than a role name "
                        + "can plausibly be."
                    ));
            }

            facts.Add(new ProposedFact(CandidateFactType.StatedRole,
                role));
            extractedValues++;
        }

        if (extractedValues == 0)
        {
            return AnalysisValidation.Rejected("The analysis result contained no extracted values.");
        }

        foreach (var inconsistency in analysis.Inconsistencies ?? [])
        {
            if (HasValue(inconsistency))
            {
                facts.Add(new ProposedFact(CandidateFactType.ObservedInconsistency,
                    Truncate(inconsistency.Trim(),
                        500)));
            }
        }

        return AnalysisValidation.Usable(facts);
    }

    /// <summary>
    /// Validates one value proposed through the capability surface. It gets the
    /// same
    /// plausibility checks and the same normalisation as a value from a full
    /// analysis.
    /// </summary>
    public static AnalysisValidation ValidateProposal(CandidateFactType factType,
        string? value)
    {
        if (!HasValue(value))
        {
            return AnalysisValidation.Rejected($"No value was proposed for {factType}.");
        }

        var trimmed = value!.Trim();

        switch (factType)
        {
            case CandidateFactType.DailyRate:
                return TryParseRate(trimmed,
                    out var rate)
                    ? Single(factType,
                        rate.ToString("0.##",
                            CultureInfo.InvariantCulture))
                    : AnalysisValidation.Rejected($"The proposed daily rate '{trimmed}' is not a " +
                        $"plausible rate.");

            case CandidateFactType.StartDate or CandidateFactType.EndDate
                or CandidateFactType.InsuranceExpiryDate:
                return TryParseDate(trimmed,
                    out var date)
                    ? Single(factType,
                        date.ToString(DateFormat,
                            CultureInfo.InvariantCulture))
                    : AnalysisValidation.Rejected($"The proposed {Describe(factType)} '{trimmed}' is " +
                        $"not a plausible date in {DateFormat} form.");

            case CandidateFactType.StatedRole:
                return trimmed.Length <= 200
                    ? Single(factType,
                        trimmed)
                    : AnalysisValidation.Rejected((
                            "The proposed role is longer than a role "
                            + "name can plausibly be."
                        ));

            case CandidateFactType.DetectedDocumentType:
                return TryParseDocumentType(trimmed,
                    out var documentType)
                    ? Single(factType,
                        documentType.ToString())
                    : AnalysisValidation.Rejected($"The proposed document type '{trimmed}' is not a " +
                        $"known document type.");

            case CandidateFactType.ObservedInconsistency:
                return Single(factType,
                    Truncate(trimmed,
                        500));

            default:
                return AnalysisValidation.Rejected($"'{factType}' is not a value that can be proposed.");
        }
    }

    private static AnalysisValidation Single(CandidateFactType factType,
        string value) =>
        AnalysisValidation.Usable([new ProposedFact(factType,
            value)]);

    private static IEnumerable<(CandidateFactType FactType, string? Raw)>
        DateFields(DocumentAnalysis analysis)
    {
        yield return (CandidateFactType.StartDate, analysis.StartDate);
        yield return (CandidateFactType.EndDate, analysis.EndDate);
        yield return (CandidateFactType.InsuranceExpiryDate, analysis
            .InsuranceExpiryDate);
    }

    private static bool HasValue(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.Trim().Equals("null",
            StringComparison.OrdinalIgnoreCase);

    private static bool TryParseDocumentType(string value,
        out DocumentType documentType)
    {
        var normalised = new string(value.Where(char.IsLetter).ToArray());
        return Enum.TryParse(normalised,
            ignoreCase: true,
            out documentType);
    }

    /// <summary>
    /// The prompt asks for a plain number, so this only strips a currency
    /// symbol or a
    /// thousands separator. Anything else is treated as a result we cannot use.
    /// </summary>
    private static bool TryParseRate(string value,
        out decimal rate)
    {
        var cleaned = new string(value.Where(character => char.IsDigit(character) || character == '.')
            .ToArray());

        return decimal.TryParse(cleaned,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out rate)
            && rate > 0m
            && rate <= MaximumPlausibleRate;
    }

    private static bool TryParseDate(string value,
        out DateOnly date) =>
        DateOnly.TryParseExact(value.Trim(),
            DateFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date)
            && date >= EarliestPlausibleDate
        && date <= LatestPlausibleDate;

    private static string Describe(CandidateFactType factType) => factType switch
    {
        CandidateFactType.StartDate => "start date",
        CandidateFactType.EndDate => "end date",
        CandidateFactType.InsuranceExpiryDate => "insurance expiry date",
        _ => "date"
    };

    private static string Truncate(string value,
        int maximumLength) =>
        value.Length <= maximumLength ? value : value[
            ..maximumLength
        ];
}

/// <summary>The verdict on one analysis result.</summary>
public sealed record AnalysisValidation(IReadOnlyList<ProposedFact> Facts,
    string? RejectionReason)
{
    [MemberNotNullWhen(
        false,
        nameof(RejectionReason)
    )]
    public bool IsUsable => RejectionReason is null;

    public static AnalysisValidation Usable(IReadOnlyList<ProposedFact> facts) => new(facts,
        null);

    public static AnalysisValidation Rejected(string reason) => new([],
        reason);
}
