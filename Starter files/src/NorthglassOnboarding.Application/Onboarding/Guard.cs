using System.Runtime.CompilerServices;

namespace NorthglassOnboarding.Application.Onboarding;

internal static class Guard
{
    public static string NotBlank(string? value,
        [CallerArgumentExpression(
            nameof(value)
        )] string? name = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("A value is required.",
                name);
        }

        return value.Trim();
    }

    public static decimal Positive(decimal value,
        [CallerArgumentExpression(
            nameof(value)
        )] string? name = null)
    {
        if (value <= 0m)
        {
            throw new ArgumentOutOfRangeException(name,
                value,
                "A value greater than zero is required.");
        }

        return value;
    }
}
