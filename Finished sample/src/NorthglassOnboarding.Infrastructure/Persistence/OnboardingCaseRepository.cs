using Microsoft.EntityFrameworkCore;
using NorthglassOnboarding.Application.Onboarding;

namespace NorthglassOnboarding.Infrastructure.Persistence;

internal sealed class OnboardingCaseRepository(OnboardingDbContext context) : IOnboardingCaseRepository
{
    public async Task<IReadOnlyList<OnboardingCase>> ListAsync(CancellationToken cancellationToken =
        default) =>
        await context.OnboardingCases
            .AsNoTracking()
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<OnboardingCase?> FindAsync(Guid id,
        CancellationToken cancellationToken = default) =>
        await context.OnboardingCases
            .Include(c => c.Documents)
            .Include(c => c.Decisions)
            .Include(c => c.CandidateFacts)
            .Include(c => c.Exceptions)
            .Include(c => c.AnalysisRuns)
            .Include(c => c.CapabilityAttempts)
            .Include(c => c.HandoffAttempts)
            .Include(c => c.Approvals)
            .Include(c => c.ApprovalCallbacks)
            .Include(c => c.ApprovalFollowUps)
            .Include(c => c.RecoveryActions)
            .Include(c => c.CoordinatorRuns).ThenInclude(r => r.Steps)
            .Include(c => c.CoordinatorRuns).ThenInclude(r => r.Handoffs)
            .FirstOrDefaultAsync(c => c.Id == id,
                cancellationToken);

    public async Task<IReadOnlyList<PendingCoordinatorRun>>
        ListRunningCoordinatorRunsAsync(CancellationToken cancellationToken = default) =>
        await context.Set<CoordinatorRun>()
            .AsNoTracking()
            .Where(run => run.Status == CoordinatorRunStatus.Running)
            .OrderBy(run => run.StartedAt)
            .Select(run => new PendingCoordinatorRun(run.OnboardingCaseId,
                run.Id,
                run.StartedAt))
            .ToListAsync(cancellationToken);

    public async Task<OnboardingCase?> FindByApprovalReferenceAsync(string externalReference,
        CancellationToken cancellationToken = default)
    {
        var caseId = await context.Set<CaseApproval>()
            .AsNoTracking()
            .Where(approval => approval.ExternalReference == externalReference)
            .Select(approval => (Guid?)approval.OnboardingCaseId)
            .FirstOrDefaultAsync(cancellationToken);

        return caseId is { } id ? await FindAsync(id,
            cancellationToken) : null;
    }

    public async Task<IReadOnlyList<Guid>> ListIdsByStatusAsync(OnboardingStatus status,
        CancellationToken cancellationToken = default) =>
        await context.OnboardingCases
            .AsNoTracking()
            .Where(c => c.Status == status)
            .OrderBy(c => c.CreatedAt)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);

    public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
        context.OnboardingCases.CountAsync(cancellationToken);

    public void Add(OnboardingCase onboardingCase) => context.OnboardingCases.Add(onboardingCase);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        context.SaveChangesAsync(cancellationToken);
}
