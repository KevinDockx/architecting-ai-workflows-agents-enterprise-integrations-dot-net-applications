using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Outbox;
using NorthglassOnboarding.Application.Rules;

namespace NorthglassOnboarding.Application.Onboarding;

/// <summary>
/// The application service the web layer talks to. Everything it does is
/// deterministic:
/// it validates input, stores the case, moves it between states it is allowed
/// to be in,
/// and records what a person decided. Document analysis is coordinated
/// elsewhere; this
/// service only ever queues it. Accepting a review requests the approvals the
/// case needs;
/// the contractor handoff is published when the last of them arrives.
/// Submissions and review decisions run
/// as the caller the host identified, never as a name passed in, and <see
/// cref="ReviewPolicy"/>
/// decides whether they may. A decision taken on a copy of the case that
/// someone else has saved
/// over since is refused with <see cref="ConcurrentCaseUpdateException"/>:
/// nothing is saved, and
/// the person looks at the case again rather than having their decision
/// replayed for them.
/// </summary>
public sealed class OnboardingCaseService(IOnboardingCaseRepository cases,
    IEngagementRepository engagements,
    IOutbox outbox,
    ApprovalRequester approvals,
    CaseRuleEvaluator rules,
    ICallerContext callerContext,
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

    public Task<IReadOnlyList<Guid>> ListCaseIdsByStatusAsync(OnboardingStatus status,
        CancellationToken cancellationToken = default) =>
        cases.ListIdsByStatusAsync(status,
            cancellationToken);

    public Task<Engagement?> FindEngagementAsync(string engagementId,
        CancellationToken cancellationToken = default) =>
        engagements.FindAsync(engagementId,
            cancellationToken);

    /// <summary>The work this case has published, oldest first.</summary>
    public Task<IReadOnlyList<OutboxMessage>> ListOutboxMessagesAsync(Guid caseId,
        CancellationToken cancellationToken = default) =>
        outbox.ListByCorrelationIdAsync(caseId,
            cancellationToken);

    public async Task<OnboardingCase> SubmitAsync(SubmitOnboardingCaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var onboardingCase = await CreateAsync(request,
            cancellationToken);

        cases.Add(onboardingCase);
        await cases.SaveChangesAsync(cancellationToken);

        return onboardingCase;
    }

    /// <summary>
    /// The path the submission form uses. Storing the case and queuing it for
    /// analysis
    /// is one unit of work, so a case can never be accepted without being
    /// queued.
    /// </summary>
    public async Task<OnboardingCase> SubmitForAnalysisAsync(SubmitOnboardingCaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var onboardingCase = await CreateAsync(request,
            cancellationToken);
        onboardingCase.BeginAnalysis(timeProvider.GetUtcNow());

        cases.Add(onboardingCase);
        await cases.SaveChangesAsync(cancellationToken);

        return onboardingCase;
    }

    /// <summary>
    /// Queues the case for analysis again, as the caller the host identified,
    /// if
    /// <see cref="ReviewPolicy"/> allows it. The background service does the
    /// analysis.
    /// </summary>
    public async Task QueueForAnalysisAsync(Guid id,
        CancellationToken cancellationToken = default)
    {
        var (onboardingCase, _) = await AuthorizeAsync(id,
            ReviewPolicy.RunAnalysis,
            cancellationToken);

        onboardingCase.BeginAnalysis(timeProvider.GetUtcNow());
        await cases.SaveChangesAsync(cancellationToken);
    }

    public Task FlagForAttentionAsync(Guid id,
        string reason,
        CancellationToken cancellationToken = default) =>
        ApplyAsync(id,
            (onboardingCase,
                at) => onboardingCase.FlagForAttention(reason,
                    at),
            cancellationToken);

    private async Task<OnboardingCase> CreateAsync(SubmitOnboardingCaseRequest request,
        CancellationToken cancellationToken)
    {
        var requester = RequireRequester();

        if (await engagements.FindAsync(request.EngagementId,
            cancellationToken) is null)
        {
            throw new ArgumentException($"Engagement '{request.EngagementId}' does not exist.",
                nameof(request));
        }

        var now = timeProvider.GetUtcNow();
        var reference = await NextReferenceAsync(now,
            cancellationToken);

        return OnboardingCase.Submit(reference,
            request,
            requester.Name,
            now);
    }

    /// <summary>
    /// The requester is the caller the host identified, never a name in the
    /// request, because the
    /// requester-is-not-approver rule is only as good as the name it compares.
    /// Any identified
    /// person may submit; with nobody identified, or an agent, nothing is
    /// submitted.
    /// </summary>
    private Caller RequireRequester()
    {
        var requester = callerContext.Current
            ?? throw new DecisionRefusedException((
                    "No caller was identified, so the onboarding request "
                    + "was not submitted."
                ));

        // An agent always acts for someone else, so it cannot be the person
        // accountable for a request.
        return requester.Role == CallerRole.CasePreparationAgent
            ? throw new DecisionRefusedException($"{requester.Name} is an agent, not a person, so it " +
                $"may not submit an onboarding request.")
            : requester;
    }

    /// <summary>
    /// Takes a submitted case into review without the model. The rules still
    /// run, through the
    /// same evaluator analysis and Review manually use, so skipping analysis
    /// never skips a
    /// finding: the insurance confirmation and the registry check are raised
    /// here too.
    /// </summary>
    public async Task BeginReviewAsync(Guid id,
        CancellationToken cancellationToken = default)
    {
        var (onboardingCase, reviewer) = await AuthorizeAsync(id,
            ReviewPolicy.BeginReview,
            cancellationToken);

        var findings = await rules.EvaluateAsync(onboardingCase,
            cancellationToken);

        onboardingCase.BeginReview(reviewer.Name,
            findings,
            timeProvider.GetUtcNow());
        await cases.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The reviewer accepts the review. A review is not an approval, so the
    /// case moves to
    /// AwaitingApproval and the approvals it needs are requested in the same
    /// unit of work. The
    /// approval references are saved with the state change; if anything fails
    /// before that,
    /// nothing is saved, and any request the platform did receive can never be
    /// matched to the
    /// case, so its callback is refused. Provisioning starts only when the last
    /// approval arrives.
    /// </summary>
    public async Task AcceptAsync(Guid id,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        var (onboardingCase, reviewer) = await AuthorizeAsync(id,
            ReviewPolicy.AcceptReview,
            cancellationToken);

        var at = timeProvider.GetUtcNow();
        await DecideAsync(onboardingCase,
            ReviewPolicy.AcceptReview,
            reviewer,
            () => onboardingCase.Accept(reviewer.Name,
                notes,
                at),
            cancellationToken);
        await approvals.RequestAsync(onboardingCase,
            at,
            cancellationToken);

        await cases.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The reviewer resolves one exception, with the reason that
    /// satisfied them.</summary>
    public async Task ResolveExceptionAsync(Guid id,
        Guid exceptionId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        // A missing reason is an input error, not a refused decision, so it is
        // not recorded.
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Resolving an exception needs a reason.",
                nameof(reason));
        }

        var (onboardingCase, reviewer) = await AuthorizeAsync(id,
            ReviewPolicy.ResolveException,
            cancellationToken);

        await DecideAsync(onboardingCase,
            ReviewPolicy.ResolveException,
            reviewer,
            () => onboardingCase.ResolveException(exceptionId,
                reviewer.Name,
                reason,
                timeProvider.GetUtcNow()),
            cancellationToken);

        await cases.SaveChangesAsync(cancellationToken);
    }

    public async Task RejectAsync(Guid id,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        var (onboardingCase, reviewer) = await AuthorizeAsync(id,
            ReviewPolicy.RejectReview,
            cancellationToken);

        onboardingCase.Reject(reviewer.Name,
            notes,
            timeProvider.GetUtcNow());
        await cases.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Loads the case and checks the caller the host identified against <see
    /// cref="ReviewPolicy"/>.
    /// A refusal is recorded on the case, with who tried, in which role and
    /// why, before it is
    /// reported, so the audit trail shows refused decisions and not only the
    /// ones that happened.
    /// </summary>
    private async Task<(OnboardingCase Case, Caller Reviewer)> AuthorizeAsync(Guid id,
        string action,
        CancellationToken cancellationToken)
    {
        var onboardingCase = await cases.FindAsync(id,
            cancellationToken)
            ?? throw new KeyNotFoundException($"Onboarding case '{id}' was not found.");

        var caller = callerContext.Current;

        if (!ReviewPolicy.IsAllowed(action,
            caller,
            onboardingCase,
            out var refusal))
        {
            await RecordRefusalAsync(onboardingCase,
                action,
                caller,
                refusal,
                cancellationToken);
            throw new DecisionRefusedException(refusal);
        }

        return (onboardingCase, caller);
    }

    /// <summary>
    /// Makes an authorized decision. When the case itself refuses it, because a
    /// blocking
    /// exception is still open or an exception may not be waived, that refusal
    /// is recorded
    /// the same way. The case refuses before it changes anything, so only the
    /// refusal is saved.
    /// </summary>
    private async Task DecideAsync(OnboardingCase onboardingCase,
        string action,
        Caller reviewer,
        Action decide,
        CancellationToken cancellationToken)
    {
        try
        {
            decide();
        }
        catch (DecisionRefusedException exception)
        {
            await RecordRefusalAsync(onboardingCase,
                action,
                reviewer,
                exception.Message,
                cancellationToken);
            throw;
        }
    }

    private async Task RecordRefusalAsync(OnboardingCase onboardingCase,
        string action,
        Caller? caller,
        string reason,
        CancellationToken cancellationToken)
    {
        onboardingCase.RecordCapabilityAttempt(action,
            ReviewPolicy.RuleFor(action)?.Effect,
            caller,
            CapabilityOutcome.Rejected,
            reason,
            timeProvider.GetUtcNow());
        await cases.SaveChangesAsync(cancellationToken);
    }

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
