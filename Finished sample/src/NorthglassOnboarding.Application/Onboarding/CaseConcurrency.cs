namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Reload-and-retry for writers that act for the system rather than for a
/// person, such as an
/// approval callback or a background service. Each attempt loads the case
/// itself and decides
/// from what is stored. When another writer saved first, the attempt is thrown
/// away and the next
/// one starts from the stored case, so the decision is made again rather than
/// replayed. A person
/// gets a clear refusal instead, because they decided on what was in front of
/// them.
/// </summary>
public static class CaseConcurrency
{
    public const int MaxAttempts = 3;

    /// <summary>Runs <paramref name="attempt"/> until it saves, at most <see
    /// cref="MaxAttempts"/> times.</summary>
    public static async Task<T> RetryAsync<T>(Func<Task<T>> attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        for (var number = 1; ; number++)
        {
            try
            {
                return await attempt();
            }
            catch (ConcurrentCaseUpdateException) when (number < MaxAttempts)
            {
                // The failed unit of work was discarded, so the next attempt
                // reads the case afresh.
            }
        }
    }
}
