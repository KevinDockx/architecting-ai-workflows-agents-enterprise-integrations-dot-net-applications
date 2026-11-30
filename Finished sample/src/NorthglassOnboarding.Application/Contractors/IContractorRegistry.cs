namespace NorthglassOnboarding.Application.Contractors;

/// <summary>
/// The contractor registry is a line-of-business system that finance owns. The
/// onboarding
/// application can look a contractor up, and the contractor handoff can ask the
/// registry to
/// create one. The case keeps only the reference the registry hands back.
/// </summary>
public interface IContractorRegistry
{
    Task<IReadOnlyList<RegisteredContractor>> FindAsync(ContractorLookup lookup,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks the registry to create a contractor. The idempotency key identifies
    /// this request,
    /// so the caller can later ask whether it got through. Throws
    /// <see cref="ContractorRegistryUnavailableException"/> when the registry
    /// refuses the call,
    /// and <see cref="TimeoutException"/> when no answer arrives, in which case
    /// the contractor
    /// may or may not exist.
    /// </summary>
    Task<ContractorReference> CreateContractorAsync(NewContractor contractor,
        string idempotencyKey,
        Guid correlationId,
        CancellationToken cancellationToken = default);

    /// <summary>Reconciliation: what, if anything, the registry holds for this
    /// idempotency key.</summary>
    Task<ContractorReference?> FindByIdempotencyKeyAsync(string idempotencyKey,
        CancellationToken cancellationToken = default);
}

/// <summary>Who to look for. The registry matches on email, or on full name and
/// company together.</summary>
public sealed record ContractorLookup(string FullName,
    string CompanyName,
    string Email);

/// <summary>
/// A contractor as the registry holds it. Most of this is the registry's
/// business and none
/// of the model's, which is why no capability returns it as it is.
/// </summary>
public sealed record RegisteredContractor(string ContractorId,
    string FullName,
    string CompanyName,
    string Email,
    string TaxReference,
    string PaymentAccount,
    DateOnly RegisteredOn,
    string Status);

/// <summary>The approved subcontractor details the registry needs to create a
/// contractor.</summary>
public sealed record NewContractor(string FullName,
    string CompanyName,
    string Email);

/// <summary>The registry's identifier for a contractor. This is all the case
/// keeps.</summary>
public sealed record ContractorReference(string ContractorId);
