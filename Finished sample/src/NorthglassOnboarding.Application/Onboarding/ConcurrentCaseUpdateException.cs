namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// Thrown when a case is saved from a copy that another writer has saved over
/// since it was
/// loaded. Every save of a case carries its concurrency token, so the losing
/// writer is stopped
/// here instead of overwriting what the winner decided. Nothing from the losing
/// unit of work was
/// saved, and it has been discarded, so the next read of the case comes from
/// the database.
/// </summary>
public sealed class ConcurrentCaseUpdateException(string message,
    Exception? innerException = null)
    : InvalidOperationException(message,
        innerException);
