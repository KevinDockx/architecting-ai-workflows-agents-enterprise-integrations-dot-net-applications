using NorthglassOnboarding.Application.Approvals;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;
using NorthglassOnboarding.Application.Rules;

namespace NorthglassOnboarding.Application.Recovery;

/// <summary>
/// The explicit ways out of NeedsAttention. Each one is a decision a person
/// makes with the
/// evidence in front of them: it needs a reason, it is authorized by <see
/// cref="RecoveryPolicy"/>,
/// and it is recorded on the case with who took it, when, why, and what came of
/// it. Refusals
/// are recorded too. Nothing here retries on its own: if someone else saved the
/// case while
/// the action was being taken, the save is refused with <see
/// cref="ConcurrentCaseUpdateException"/>,
/// nothing is recorded, and the person looks at the case again before deciding.
/// </summary>
public sealed class CaseRecoveryService(IOnboardingCaseRepository cases,
    IOutbox outbox,
    ICallerContext callerContext,
    CaseRuleEvaluator rules,
    ApprovalRequester approvals,
    IContractorRegistry registry,
    TimeProvider timeProvider)
{
    /// <summary>AnalysisUnavailable: review without the model. The
    /// deterministic rules still run.</summary>
    public Task<RecoveryResult> ReviewManuallyAsync(Guid caseId,
        string reason,
        CancellationToken cancellationToken = default) =>
        RunAsync(caseId,
            RecoveryActionType.ReviewManually,
            reason,
            async (onboardingCase,
                actor,
                at) =>
        {
            var findings = await rules.EvaluateAsync(onboardingCase,
                cancellationToken);
            onboardingCase.ReviewManually(actor.Name,
                reason,
                findings,
                at);

            return $"The case is in NeedsReview for a review without the model. The deterministic rules " +
                $"raised {findings.Count} finding(s).";
        },
            cancellationToken);

    /// <summary>
    /// HandoffFailed: reconcile by the original idempotency key first, then
    /// re-queue the original
    /// message, with that same key. A new key would let the registry create a
    /// second contractor,
    /// and a second message would break the one-handoff-per-key rule the
    /// database enforces.
    /// </summary>
    public Task<RecoveryResult> RetryHandoffAsync(Guid caseId,
        string reason,
        CancellationToken cancellationToken = default) =>
        RunAsync(caseId,
            RecoveryActionType.RetryHandoff,
            reason,
            async (onboardingCase,
                actor,
                at) =>
        {
            var latest = (await outbox.ListByCorrelationIdAsync(onboardingCase.Id,
                cancellationToken))
                .LastOrDefault(message => message.Type == ContractorHandoff.MessageType)
                ?? throw new DecisionRefusedException($"Case {onboardingCase.Reference} has no earlier " +
                    $"contractor handoff to retry.");

            var original = await outbox.FindAsync(latest.Id,
                cancellationToken)
                ?? throw new DecisionRefusedException($"Case {onboardingCase.Reference} has no earlier " +
                    $"contractor handoff to retry.");

            if (original.State != OutboxMessageState.Failed)
            {
                throw new DecisionRefusedException($"The contractor handoff for case " +
                    $"{onboardingCase.Reference} is {original.State}, so there is nothing to retry.");
            }

            var key = original.ReadPayload<CreateContractorMessage>()
                .IdempotencyKey;

            ContractorReference? existing = null;
            var note = string.Empty;
            try
            {
                existing = await registry.FindByIdempotencyKeyAsync(key,
                    cancellationToken);
            }
            catch (Exception exception) when (exception
                is ContractorRegistryUnavailableException or TimeoutException)
            {
                note =
                    $" Reconciliation could not reach the registry ({exception.Message}); the handler " +
                        $"asks again before it creates anything.";
            }

            onboardingCase.RetryHandoff(actor.Name,
                reason,
                at);

            if (existing is not null)
            {
                var attempt = onboardingCase.HandoffAttempts.Select(handoff => handoff.Attempt)
                    .DefaultIfEmpty(0).Max() + 1;
                onboardingCase.RecordHandoffAttempt(key,
                    attempt,
                    HandoffOutcome.Reconciled,
                    $"Recovery reconciled by the original key: the registry already holds " +
                        $"{existing.ContractorId}. Nothing was created.",
                    at);
                onboardingCase.CompleteProvisioning(existing.ContractorId,
                    at);

                return $"Reconciled by the original key {key}: the registry already holds " +
                    $"{existing.ContractorId}, so the case is Completed without a new handoff.";
            }

            original.Requeue(at);
            return $"The registry holds nothing for the original key {key}, so the original handoff was " +
                $"re-queued with that same key.{note}";
        },
            cancellationToken);

    /// <summary>ApprovalExpired: request the required approvals again, at the
    /// current case version.</summary>
    public Task<RecoveryResult> RequestApprovalAgainAsync(Guid caseId,
        string reason,
        CancellationToken cancellationToken = default) =>
        RunAsync(caseId,
            RecoveryActionType.RequestApprovalAgain,
            reason,
            async (onboardingCase,
                actor,
                at) =>
        {
            onboardingCase.RequestApprovalAgain(actor.Name,
                reason,
                at);
            var requested = await approvals.RequestAsync(onboardingCase,
                at,
                cancellationToken);

            return $"Requested {requested.Count} approval(s) again for version {onboardingCase.Version}: " +
                $"{string.Join(", ", requested.Select(approval => approval.ExternalReference))}. " +
                    $"Answers to the expired requests are now stale.";
        },
            cancellationToken);

    /// <summary>Any category: stop the case.</summary>
    public Task<RecoveryResult> RejectAsync(Guid caseId,
        string reason,
        CancellationToken cancellationToken = default) =>
        RunAsync(caseId,
            RecoveryActionType.Reject,
            reason,
            (onboardingCase,
                actor,
                at) =>
        {
            onboardingCase.Reject(actor.Name,
                reason,
                at);
            return Task.FromResult("The case is Rejected.");
        },
            cancellationToken);

    private async Task<RecoveryResult> RunAsync(Guid caseId,
        RecoveryActionType action,
        string reason,
        Func<OnboardingCase, Caller, DateTimeOffset, Task<string>> perform,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("A recovery action needs a reason.",
                nameof(reason));
        }

        var onboardingCase = await cases.FindAsync(caseId,
            cancellationToken)
            ?? throw new KeyNotFoundException($"Onboarding case '{caseId}' was not found.");

        var category = onboardingCase.AttentionReason;
        var caller = callerContext.Current;
        var at = timeProvider.GetUtcNow();

        if (!RecoveryPolicy.IsAllowed(action,
            caller,
            onboardingCase,
            out var refusal))
        {
            onboardingCase.RecordRecoveryAction(action,
                category,
                caller,
                reason,
                RecoveryOutcome.Refused,
                refusal,
                at);
            await cases.SaveChangesAsync(cancellationToken);
            return new RecoveryResult(RecoveryOutcome.Refused,
                refusal);
        }

        var detail = await perform(onboardingCase,
            caller,
            at);
        onboardingCase.RecordRecoveryAction(action,
            category,
            caller,
            reason,
            RecoveryOutcome.Completed,
            detail,
            at);

        // The recovery, its evidence, and any re-queued handoff are committed
        // together.
        await cases.SaveChangesAsync(cancellationToken);
        return new RecoveryResult(RecoveryOutcome.Completed,
            detail);
    }
}

public sealed record RecoveryResult(RecoveryOutcome Outcome,
    string Detail);
