using System.Text.Json;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// The arguments a model would send, as the capability panel sends them: every
/// field at
/// once. Each capability binds only the ones it declares.
/// </summary>
internal static class CapabilityCalls
{
    public static Dictionary<string, string> Arguments(Guid caseId,
        string documentType = "StatementOfWork",
        string field = "DailyRate",
        string value = "950",
        string reason =
            "The statement of work quotes a rate above the engagement maximum.") =>
        new()
        {
            [
                "caseId"
            ] = caseId.ToString(),
            [
                "documentType"
            ] = documentType,
            [
                "field"
            ] = field,
            [
                "value"
            ] = value,
            [
                "reason"
            ] = reason
        };

    public static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    public static string[] PropertyNames(JsonElement element) =>
        [.. element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)];
}
