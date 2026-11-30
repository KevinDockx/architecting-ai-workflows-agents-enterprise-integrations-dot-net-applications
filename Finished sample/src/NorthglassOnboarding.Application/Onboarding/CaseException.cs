using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Something about this case that a person has to resolve. Exceptions are
/// produced by
/// the deterministic rule set, never by the model, so the same case always
/// produces
/// the same exceptions. Each one is routed to an owning role by <see
/// cref="ExceptionRouting"/>,
/// and a resolution records who resolved it, when, and why.
/// </summary>
public sealed class CaseException
{
    private const int MaximumValueLength = 300;

    private CaseException()
    {
    }

    internal CaseException(Guid onboardingCaseId,
        RuleFinding finding,
        DateTimeOffset detectedAt,
        int caseVersion)
    {
        ArgumentNullException.ThrowIfNull(finding);

        Id = Guid.NewGuid();
        OnboardingCaseId = onboardingCaseId;
        RuleId = Guard.NotBlank(finding.RuleId);
        Severity = finding.Severity;
        Description = Guard.NotBlank(finding.Description);
        OwnerRole = ExceptionRouting.RouteFor(RuleId).Owner;
        SubmittedValue = Shorten(finding.SubmittedValue);
        FoundValue = Shorten(finding.FoundValue);
        FoundIn = Shorten(finding.FoundIn);
        DetectedAt = detectedAt;
        CaseVersion = caseVersion;
    }

    public Guid Id { get; private set; }

    public Guid OnboardingCaseId { get; private set; }

    public string RuleId { get; private set; } = string.Empty;

    public CaseExceptionSeverity Severity { get; private set; }

    public string Description { get; private set; } = string.Empty;

    /// <summary>The role this exception is routed to, taken from the routing
    /// table.</summary>
    public CallerRole OwnerRole { get; private set; }

    /// <summary>What a person submitted, when the exception is a conflict with
    /// it.</summary>
    public string? SubmittedValue { get; private set; }

    /// <summary>The value the submitted one conflicts with.</summary>
    public string? FoundValue { get; private set; }

    /// <summary>Where <see cref="FoundValue"/> came from: a document and who
    /// proposed it, or reference data.</summary>
    public string? FoundIn { get; private set; }

    public DateTimeOffset DetectedAt { get; private set; }

    public int CaseVersion { get; private set; }

    public string? ResolvedBy { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    /// <summary>Why the person who resolved it was satisfied. Always
    /// given.</summary>
    public string? Resolution { get; private set; }

    public bool IsResolved => ResolvedAt is not null;

    public bool IsOpenAndBlocking => Severity == CaseExceptionSeverity.Blocking
        && !IsResolved;

    /// <summary>
    /// Whether <paramref name="finding"/> is this exception found again: the
    /// same rule, severity and
    /// material values, the submitted value and the value it conflicts with.
    /// Where a value came from
    /// is provenance, not a material value, so the same value proposed again is
    /// the same finding. A
    /// finding that carries no values, such as a missing document, is
    /// identified by its description.
    /// </summary>
    internal bool Describes(RuleFinding finding) =>
        RuleId == finding.RuleId
        && Severity == finding.Severity
        && SubmittedValue == Shorten(finding.SubmittedValue)
        && FoundValue == Shorten(finding.FoundValue)
        && (SubmittedValue is not null || FoundValue is not null || Description
            == finding.Description);

    internal void Resolve(string resolvedBy,
        string resolution,
        DateTimeOffset at)
    {
        ResolvedBy = Guard.NotBlank(resolvedBy);
        Resolution = Guard.NotBlank(resolution);
        ResolvedAt = at;
    }

    private static string? Shorten(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null
        : value.Length <= MaximumValueLength ? value.Trim()
        : value[
            ..MaximumValueLength
        ];
}
