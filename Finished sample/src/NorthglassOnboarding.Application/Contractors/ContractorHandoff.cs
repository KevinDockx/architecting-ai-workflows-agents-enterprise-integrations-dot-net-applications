using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Application.Outbox;

namespace NorthglassOnboarding.Application.Contractors;

/// <summary>
/// The work a case publishes when it enters Provisioning: create the contractor
/// in finance's
/// registry. The idempotency key comes from the case and its version, so every
/// attempt at
/// this provisioning step, from any process, sends the same key.
/// </summary>
public static class ContractorHandoff
{
    public const string MessageType = "CreateContractor";

    public static CreateContractorMessage PayloadFor(OnboardingCase onboardingCase)
    {
        ArgumentNullException.ThrowIfNull(onboardingCase);

        if (onboardingCase.Status != OnboardingStatus.Provisioning)
        {
            throw new InvalidOperationException($"Case {onboardingCase.Reference} is " +
                $"{onboardingCase.Status}; only a case in Provisioning hands off to the registry.");
        }

        return new CreateContractorMessage(onboardingCase.Id,
            IdempotencyKeyFor(onboardingCase),
            new NewContractor(onboardingCase.SubcontractorFullName,
                onboardingCase.SubcontractorCompanyName,
                onboardingCase.SubcontractorEmail));
    }

    /// <summary>
    /// The outbox message for the case, correlated by the case id. The key is
    /// stored on the message
    /// too, and the database allows one CreateContractor message per case and
    /// key, so two writers
    /// that both saw the last approval cannot both publish a handoff. A retried
    /// handoff re-queues
    /// this message rather than publishing another.
    /// </summary>
    public static OutboxMessage MessageFor(OnboardingCase onboardingCase,
        DateTimeOffset at)
    {
        var payload = PayloadFor(onboardingCase);
        return OutboxMessage.Create(MessageType,
            onboardingCase.Id,
            payload,
            at,
            payload.IdempotencyKey);
    }

    private static string IdempotencyKeyFor(OnboardingCase onboardingCase) =>
        $"{onboardingCase.Id}:v{onboardingCase.Version}";
}

public sealed record CreateContractorMessage(Guid CaseId,
    string IdempotencyKey,
    NewContractor Contractor);
