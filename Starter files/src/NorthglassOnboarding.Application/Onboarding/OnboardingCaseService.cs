namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// The application service the web layer talks to. Everything it does today is
/// deterministic: it validates input, stores the case, and records what a
/// person decided. This is the seam where AI-assisted document analysis will
/// attach later, because this layer decides what happens to a case.
/// </summary>
public sealed class OnboardingCaseService(IOnboardingCaseRepository cases,
    IEngagementRepository engagements,
    TimeProvider timeProvider)
{
    public Task<IReadOnlyList<OnboardingCase>> ListCasesAsync(CancellationToken cancellationToken =
        default) =>
        cases.ListAsync(cancellationToken);

    public Task<OnboardingCase?> FindCaseAsync(Guid id,
        CancellationToken cancellationToken = default) =>
        cases.FindAsync(id,
            cancellationToken);

    public Task<IReadOnlyList<Engagement>> ListEngagementsAsync(CancellationToken cancellationToken =
        default) =>
        engagements.ListAsync(cancellationToken);

    public Task<Engagement?> FindEngagementAsync(string engagementId,
        CancellationToken cancellationToken = default) =>
        engagements.FindAsync(engagementId,
            cancellationToken);

    public async Task<OnboardingCase> SubmitAsync(SubmitOnboardingCaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (await engagements.FindAsync(request.EngagementId,
            cancellationToken) is null)
        {
            throw new ArgumentException($"Engagement '{request.EngagementId}' does not exist.",
                nameof(request));
        }

        var now = timeProvider.GetUtcNow();
        var reference = await NextReferenceAsync(now,
            cancellationToken);
        var onboardingCase = OnboardingCase.Submit(reference,
            request,
            now);

        cases.Add(onboardingCase);
        await cases.SaveChangesAsync(cancellationToken);

        return onboardingCase;
    }

    public Task BeginReviewAsync(Guid id,
        string reviewer,
        CancellationToken cancellationToken = default) =>
        ApplyAsync(id,
            (onboardingCase,
                at) => onboardingCase.BeginReview(reviewer,
                    at),
            cancellationToken);

    public Task AcceptAsync(Guid id,
        string reviewer,
        string? notes,
        CancellationToken cancellationToken = default) =>
        ApplyAsync(id,
            (onboardingCase,
                at) => onboardingCase.Accept(reviewer,
                    notes,
                    at),
            cancellationToken);

    public Task RejectAsync(Guid id,
        string reviewer,
        string? notes,
        CancellationToken cancellationToken = default) =>
        ApplyAsync(id,
            (onboardingCase,
                at) => onboardingCase.Reject(reviewer,
                    notes,
                    at),
            cancellationToken);

    private async Task ApplyAsync(Guid id,
        Action<OnboardingCase, DateTimeOffset> change,
        CancellationToken cancellationToken)
    {
        var onboardingCase = await cases.FindAsync(id,
            cancellationToken)
            ?? throw new KeyNotFoundException($"Onboarding case '{id}' was not found.");

        change(onboardingCase,
            timeProvider.GetUtcNow());
        await cases.SaveChangesAsync(cancellationToken);
    }

    private async Task<string> NextReferenceAsync(DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var sequence = await cases.CountAsync(cancellationToken) + 1;
        return $"ONB-{now:yyyy}-{sequence:D4}";
    }
}
