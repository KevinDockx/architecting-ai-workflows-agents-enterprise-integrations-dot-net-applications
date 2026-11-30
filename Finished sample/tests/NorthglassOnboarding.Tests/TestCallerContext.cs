using NorthglassOnboarding.Application.Capabilities;

namespace NorthglassOnboarding.Tests;

/// <summary>The caller a test acts as. Null means the host identified
/// nobody.</summary>
internal sealed class TestCallerContext(Caller? caller) : ICallerContext
{
    public static readonly Caller OperationsReviewer = new("Dana Okafor (operations)",
        CallerRole.OperationsReviewer);

    public static readonly Caller EngagementManager = new("Marek Hollands (engagement manager)",
        CallerRole.EngagementManager);

    public static readonly Caller FinanceApprover = new("Lena Brandt (finance)",
        CallerRole.FinanceApprover);

    public Caller? Current { get; } = caller;
}
