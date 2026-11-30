using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace NorthglassOnboarding.Infrastructure.Persistence;

/// <summary>
/// Stores a structured result with a fixed shape, such as a review package, as
/// one readable JSON
/// value. Only the contract's own fields are stored, so nothing else the model
/// said comes along.
/// </summary>
internal static class StructuredJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static ValueConverter<T, string> Converter<T>()
        where T : class? =>
        new(value => Serialize(value),
            json => Deserialize<T>(json));

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value,
        Options);

    private static T Deserialize<T>(string json)
        where T : class? =>
        JsonSerializer.Deserialize<T>(json,
            Options)
            ?? throw new InvalidOperationException($"A stored {typeof(T).Name} could not be read.");
}
