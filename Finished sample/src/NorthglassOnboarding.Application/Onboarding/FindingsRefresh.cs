namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// What running the rules again on a case in review changed: the exceptions it
/// raised, and the
/// open ones it no longer found. Those stay open, because only a person clears
/// an exception.
/// </summary>
public sealed record FindingsRefresh(IReadOnlyList<CaseException> Raised,
    IReadOnlyList<CaseException> StillOpenButNoLongerFound)
{
    /// <summary>One line for the capability log.</summary>
    public string Describe()
    {
        var raised = Raised.Count == 0
            ? "no new exception"
            : $"raised {string.Join(", ",
                Raised.Select(caseException => $"{caseException.RuleId} ({caseException.Severity})"))}";

        var stillOpen = StillOpenButNoLongerFound.Count == 0
            ? string.Empty
            : $"; no longer found but still open until a reviewer resolves it: " +
              string.Join(", ",
                  StillOpenButNoLongerFound.Select(caseException => caseException.RuleId));

        return $"The rules ran again: {raised}{stillOpen}.";
    }
}