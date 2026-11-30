using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;

namespace NorthglassOnboarding.Application.Approvals;

/// <summary>
/// Handles an approval result the platform calls back with. The callback is
/// matched to a
/// request by its external reference and to the case it names; the case then
/// decides whether
/// the answer is current, a duplicate, stale, or not from someone who may give
/// it. When the
/// last required approval is applied, the case enters Provisioning and the
/// contractor handoff
/// joins the same unit of work as that state change.
///
/// Two callbacks for the same case can arrive at the same moment, such as the
/// two required
/// approvals, or two copies of the last one. Each is decided against the case
/// as loaded, and the
/// case's concurrency token stops the second save. The loser is then decided
/// again from the stored
/// case, where it is a duplicate or the approval that completes the set, never
/// a second handoff.
/// </summary>
public sealed class ApprovalCallbackService(IOnboardingCaseRepository cases,
    IOutbox outbox,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Handles one callback. When the case keeps changing underneath it, it
    /// gives up after
    /// <see cref="CaseConcurrency.MaxAttempts"/> attempts with <see
    /// cref="ConcurrentCaseUpdateException"/>,
    /// having recorded nothing, so the platform can deliver it again.
    /// </summary>
    public Task<ApprovalCallbackResult> HandleAsync(ApprovalCallback callback,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(callback);

        if (string.IsNullOrWhiteSpace(callback.ExternalReference))
        {
            return Task.FromResult(new ApprovalCallbackResult(ApprovalCallbackOutcome.Refused,
                "The callback carries no approval reference.",
                null));
        }

        return CaseConcurrency.RetryAsync(() => DecideAsync(callback,
            cancellationToken));
    }

    private async Task<ApprovalCallbackResult> DecideAsync(ApprovalCallback callback,
        CancellationToken cancellationToken)
    {
        var at = timeProvider.GetUtcNow();
        var reference = callback.ExternalReference.Trim();
        var decidedBy = callback.DecidedBy ?? string.Empty;

        var owner = await cases.FindByApprovalReferenceAsync(reference,
            cancellationToken);
        if (owner is null)
        {
            var detail =
                $"Refused: no approval request with reference {reference} exists.";
            var named = await cases.FindAsync(callback.CaseId,
                cancellationToken);
            if (named is not null)
            {
                named.RecordRefusedApprovalCallback(reference,
                    callback.Outcome,
                    decidedBy,
                    detail,
                    at);
                await cases.SaveChangesAsync(cancellationToken);
            }

            return new ApprovalCallbackResult(ApprovalCallbackOutcome.Refused,
                detail,
                named?.Id);
        }

        if (owner.Id != callback.CaseId)
        {
            var detail = $"Refused: {reference} belongs to case {owner.Reference}, but the callback " +
                $"named case {callback.CaseId}.";
            owner.RecordRefusedApprovalCallback(reference,
                callback.Outcome,
                decidedBy,
                detail,
                at);
            await cases.SaveChangesAsync(cancellationToken);

            return new ApprovalCallbackResult(ApprovalCallbackOutcome.Refused,
                detail,
                owner.Id);
        }

        var wasProvisioning = owner.Status == OnboardingStatus.Provisioning;
        var record = owner.ReceiveApprovalCallback(reference,
            callback.Outcome,
            decidedBy,
            callback.Comment,
            at);

        if (!wasProvisioning && owner.Status == OnboardingStatus.Provisioning)
        {
            outbox.Add(ContractorHandoff.MessageFor(owner,
                at));
        }

        // One SaveChanges: the callback evidence, the decision, the state
        // change and the outbox message.
        await cases.SaveChangesAsync(cancellationToken);

        return new ApprovalCallbackResult(record.Outcome,
            record.Detail,
            owner.Id);
    }
}

/// <summary>What the approval platform reports about one request.</summary>
public sealed record ApprovalCallback(string ExternalReference,
    Guid CaseId,
    ApprovalOutcome Outcome,
    string? DecidedBy,
    string? Comment);

/// <summary>What the application did with a callback. <paramref name="CaseId"/>
/// is null when no case could be identified.</summary>
public sealed record ApprovalCallbackResult(ApprovalCallbackOutcome Outcome,
    string Detail,
    Guid? CaseId);
