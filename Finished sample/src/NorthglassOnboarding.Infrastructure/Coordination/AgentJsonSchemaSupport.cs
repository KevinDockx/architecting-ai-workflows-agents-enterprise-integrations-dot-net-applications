namespace NorthglassOnboarding.Infrastructure.Coordination;

/// <summary>
/// Remembers, for the life of the process, that the deployment rejected a JSON
/// schema response
/// format, so the agents stop asking for one. Document analysis keeps the same
/// memory for itself.
/// </summary>
internal sealed class AgentJsonSchemaSupport
{
    private int _rejected;

    public bool IsRejected => Volatile.Read(ref _rejected) == 1;

    /// <summary>Records the rejection. Returns true only the first time, so the
    /// fallback is logged once.</summary>
    public bool MarkRejected() => Interlocked.Exchange(ref _rejected,
        1) == 0;
}
