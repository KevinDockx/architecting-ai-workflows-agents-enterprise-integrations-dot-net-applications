using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;

namespace NorthglassOnboarding.Application.Contractors;

/// <summary>
/// Hands an accepted case to finance's contractor registry. The same message
/// can arrive more
/// than once, so the handler checks the case and asks the registry before it
/// creates
/// anything. An ambiguous timeout is reconciled before it is ever retried.
/// </summary>
public sealed class CreateContractorHandler(IOnboardingCaseRepository cases,
    IContractorRegistry registry,
    TimeProvider timeProvider) : IOutboxMessageHandler
{
    public string MessageType => ContractorHandoff.MessageType;

    public async Task<OutboxHandlingResult> HandleAsync(OutboxMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var handoff = message.ReadPayload<CreateContractorMessage>();
        var onboardingCase = await cases.FindAsync(handoff.CaseId,
            cancellationToken);

        // A repeat delivery for a case that has already moved on changes
        // nothing.
        if (onboardingCase is not { Status: OnboardingStatus.Provisioning })
        {
            return OutboxHandlingResult.Done;
        }

        try
        {
            // Ask first. If an earlier attempt got through, the registry
            // already holds this key.
            if (await registry.FindByIdempotencyKeyAsync(handoff.IdempotencyKey,
                cancellationToken) is { } existing)
            {
                return Complete(onboardingCase,
                    handoff,
                    message.Attempts,
                    existing,
                    HandoffOutcome.Reconciled,
                    $"The registry already holds {existing.ContractorId} for this key. Nothing was " +
                        $"created.");
            }

            try
            {
                var created = await registry.CreateContractorAsync(handoff.Contractor,
                    handoff.IdempotencyKey,
                    message.CorrelationId,
                    cancellationToken);

                return Complete(onboardingCase,
                    handoff,
                    message.Attempts,
                    created,
                    HandoffOutcome.Created,
                    $"The registry created {created.ContractorId}.");
            }
            catch (TimeoutException)
            {
                // Ambiguous: the registry may have created the contractor
                // before the answer was
                // lost. Retrying blindly could create a second one, so ask the
                // registry first.
                if (await registry.FindByIdempotencyKeyAsync(handoff.IdempotencyKey,
                    cancellationToken) is { } reconciled)
                {
                    return Complete(onboardingCase,
                        handoff,
                        message.Attempts,
                        reconciled,
                        HandoffOutcome.Reconciled,
                        $"The create call timed out. Reconciled by key: the registry holds " +
                            $"{reconciled.ContractorId}, so nothing was created twice.");
                }

                return Fail(onboardingCase,
                    handoff,
                    message.Attempts,
                    (
                        "The create call timed out and the registry "
                        + "holds nothing for this key, so it is safe to "
                        + "try again."
                    ));
            }
        }
        catch (Exception exception) when (exception
            is ContractorRegistryUnavailableException or TimeoutException)
        {
            return Fail(onboardingCase,
                handoff,
                message.Attempts,
                exception.Message);
        }
    }

    public async Task GiveUpAsync(OutboxMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var handoff = message.ReadPayload<CreateContractorMessage>();
        var onboardingCase = await cases.FindAsync(handoff.CaseId,
            cancellationToken);
        if (onboardingCase is not { Status: OnboardingStatus.Provisioning })
        {
            return;
        }

        var reason =
            $"The contractor registry handoff did not complete after {message.Attempts} attempt(s). " +
            $"Last error: {message.LastError} Idempotency key {handoff.IdempotencyKey}.";

        var at = timeProvider.GetUtcNow();
        onboardingCase.RecordHandoffAttempt(handoff.IdempotencyKey,
            message.Attempts,
            HandoffOutcome.GaveUp,
            reason,
            at);
        onboardingCase.FlagHandoffForAttention(reason,
            at);
    }

    private OutboxHandlingResult Complete(OnboardingCase onboardingCase,
        CreateContractorMessage handoff,
        int attempt,
        ContractorReference contractor,
        HandoffOutcome outcome,
        string detail)
    {
        var at = timeProvider.GetUtcNow();
        onboardingCase.RecordHandoffAttempt(handoff.IdempotencyKey,
            attempt,
            outcome,
            detail,
            at);
        onboardingCase.CompleteProvisioning(contractor.ContractorId,
            at);

        return OutboxHandlingResult.Done;
    }

    private OutboxHandlingResult Fail(OnboardingCase onboardingCase,
        CreateContractorMessage handoff,
        int attempt,
        string reason)
    {
        onboardingCase.RecordHandoffAttempt(handoff.IdempotencyKey,
            attempt,
            HandoffOutcome.Failed,
            reason,
            timeProvider.GetUtcNow());

        return OutboxHandlingResult.Retry(reason);
    }
}
