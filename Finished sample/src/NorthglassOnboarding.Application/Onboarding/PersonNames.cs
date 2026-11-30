namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// People are recorded as "Name (role)" in some places and as a bare name in
/// others, so
/// comparing two people ignores the role suffix.
/// </summary>
public static class PersonNames
{
    public static bool IsSamePerson(string? left,
        string? right) =>
        !string.IsNullOrWhiteSpace(left)
        && !string.IsNullOrWhiteSpace(right)
        && string.Equals(NameOnly(left),
            NameOnly(right),
            StringComparison.OrdinalIgnoreCase);

    public static string NameOnly(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var parenthesis = value.IndexOf('(',
            StringComparison.Ordinal);
        return (parenthesis < 0 ? value : value[
            ..parenthesis
        ]).Trim();
    }
}
