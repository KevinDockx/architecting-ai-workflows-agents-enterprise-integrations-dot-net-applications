using NorthglassOnboarding.Application.Approvals;

namespace NorthglassOnboarding.Web.Background;

/// <summary>
/// Checks approvals that are still waiting against their reminder, escalation
/// and expiry
/// points. The deadlines are stored on each request, so a restart loses
/// nothing: whatever
/// fell due while the process was down is recorded on the next tick.
/// </summary>
internal sealed class ApprovalDeadlineWorker(IServiceScopeFactory scopeFactory,
    ILogger<ApprovalDeadlineWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var events = await scope.ServiceProvider
                    .GetRequiredService<ApprovalDeadlineService>()
                    .CheckAsync(stoppingToken);

                foreach (var deadline in events)
                {
                    logger.LogWarning("Approval {Kind} on case {CaseReference}: {Detail}",
                        deadline.Kind,
                        deadline.CaseReference,
                        deadline.Detail);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken
            .IsCancellationRequested)
        {
            // The host is shutting down. The deadlines are stored, so nothing
            // is lost.
        }
    }
}
