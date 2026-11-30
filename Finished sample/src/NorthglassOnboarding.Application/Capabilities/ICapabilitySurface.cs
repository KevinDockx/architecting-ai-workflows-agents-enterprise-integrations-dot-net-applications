namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>
/// The model-callable surface as the rest of the application sees it: what is
/// on it, and
/// a way to call one capability by name with the same arguments a model would
/// send. The
/// surface is the only way in, so a capability that is not on it cannot be
/// called this way.
/// </summary>
public interface ICapabilitySurface
{
    IReadOnlyList<CapabilityDescription> Capabilities { get; }

    /// <summary>
    /// Calls one capability as the current caller and returns the JSON a model
    /// would get back.
    /// Throws <see cref="KeyNotFoundException"/> for a name that is not on the
    /// surface.
    /// </summary>
    Task<string> InvokeAsync(string capabilityName,
        IReadOnlyDictionary<string, string> arguments,
        CancellationToken cancellationToken = default);
}

/// <summary>A capability's name and the description a model is given for
/// it.</summary>
public sealed record CapabilityDescription(string Name,
    string Description);
