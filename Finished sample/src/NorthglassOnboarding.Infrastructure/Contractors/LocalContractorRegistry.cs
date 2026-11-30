using NorthglassOnboarding.Application.Contractors;

namespace NorthglassOnboarding.Infrastructure.Contractors;

/// <summary>
/// A local simulator for the contractor registry. The real registry belongs to
/// finance and
/// lives outside this application, so the simulator keeps its records in memory
/// instead of
/// in the onboarding database, and forgets the contractors it created when the
/// process stops.
///
/// Its fault mode can be switched at runtime from the Simulators page. The
/// faults apply to
/// the handoff operations, creating a contractor and looking one up by
/// idempotency key. The
/// lookup by name and email stays well-behaved, so the capability panel keeps
/// working.
/// </summary>
public sealed class LocalContractorRegistry : IContractorRegistry
{
    private static readonly IReadOnlyList<RegisteredContractor>
        SeededContractors =
    [
        // Already registered from an earlier engagement. This is the
        // subcontractor in the
        // mismatch-case sample set, so submitting that set produces a
        // duplicate.
        new(ContractorId: "CTR-0412",
            FullName: "Rasmus Tolvanen",
            CompanyName: "Tolvanen Consulting Oy",
            Email: "rasmus@tolvanen.example",
            TaxReference: "FI-0412-TAX-EXAMPLE",
            PaymentAccount: "FI00 EXAMPLE 0000 0412",
            RegisteredOn: new DateOnly(2025,
                2,
                17),
            Status: "Active"),
        new(ContractorId: "CTR-0377",
            FullName: "Maja Lindqvist",
            CompanyName: "Lindqvist Data AB",
            Email: "maja@lindqvistdata.example",
            TaxReference: "SE-0377-TAX-EXAMPLE",
            PaymentAccount: "SE00 EXAMPLE 0000 0377",
            RegisteredOn: new DateOnly(2024,
                9,
                2),
            Status: "Active"),
        new(ContractorId: "CTR-0298",
            FullName: "Owen Achterberg",
            CompanyName: "Achterberg Cloud BV",
            Email: "owen@achterbergcloud.example",
            TaxReference: "NL-0298-TAX-EXAMPLE",
            PaymentAccount: "NL00 EXAMPLE 0000 0298",
            RegisteredOn: new DateOnly(2023,
                6,
                12),
            Status: "Inactive")
    ];

    private readonly Lock _gate = new();
    private readonly List<SimulatedContractor> _created = [];
    private ContractorRegistryMode _mode = ContractorRegistryMode.Normal;
    private TimeSpan _slowDelay = TimeSpan.FromSeconds(5);

    public ContractorRegistryMode Mode
    {
        get { lock (_gate) { return _mode; } }
    }

    public TimeSpan SlowDelay
    {
        get { lock (_gate) { return _slowDelay; } }
    }

    /// <summary>Every contractor the simulator created since the process
    /// started, oldest first.</summary>
    public IReadOnlyList<SimulatedContractor> CreatedContractors
    {
        get { lock (_gate) { return [.. _created]; } }
    }

    public void Configure(ContractorRegistryMode mode,
        TimeSpan slowDelay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(slowDelay,
            TimeSpan.Zero);

        lock (_gate)
        {
            _mode = mode;
            _slowDelay = slowDelay;
        }
    }

    public Task<IReadOnlyList<RegisteredContractor>> FindAsync(ContractorLookup lookup,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        IReadOnlyList<RegisteredContractor> matches =
            [.. AllContractors().Where(contractor => Matches(contractor,
                lookup))];

        return Task.FromResult(matches);
    }

    public async Task<ContractorReference> CreateContractorAsync(NewContractor contractor,
        string idempotencyKey,
        Guid correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contractor);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        var mode = await ApplyFaultAsync(cancellationToken);

        SimulatedContractor created;
        lock (_gate)
        {
            // The registry stores the caller's key but, like many
            // line-of-business systems,
            // does not refuse a second create that carries it. Avoiding a
            // duplicate is the
            // caller's job, which is why the handoff reconciles before it
            // retries.
            created = new SimulatedContractor($"CTR-{1001 + _created.Count}",
                idempotencyKey,
                correlationId,
                contractor.FullName,
                contractor.CompanyName,
                contractor.Email,
                DateTimeOffset.UtcNow);
            _created.Add(created);
        }

        if (mode == ContractorRegistryMode.AmbiguousTimeout)
        {
            // The contractor exists now, but the caller never hears about it.
            throw new TimeoutException("The contractor registry did not answer in time.");
        }

        return new ContractorReference(created.ContractorId);
    }

    public async Task<ContractorReference?> FindByIdempotencyKeyAsync(string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        await ApplyFaultAsync(cancellationToken);

        lock (_gate)
        {
            var match = _created.FirstOrDefault(contractor => contractor.IdempotencyKey == idempotencyKey);
            return match is null ? null : new ContractorReference(match.ContractorId);
        }
    }

    private async Task<ContractorRegistryMode> ApplyFaultAsync(CancellationToken cancellationToken)
    {
        ContractorRegistryMode mode;
        TimeSpan delay;
        lock (_gate)
        {
            (mode, delay) = (_mode, _slowDelay);
        }

        switch (mode)
        {
            case ContractorRegistryMode.Slow:
                await Task.Delay(delay,
                    cancellationToken);
                break;
            case ContractorRegistryMode.Unavailable:
                throw new ContractorRegistryUnavailableException("The contractor registry is unavailable.");
        }

        return mode;
    }

    private IEnumerable<RegisteredContractor> AllContractors() =>
        SeededContractors.Concat(CreatedContractors.Select(created => new RegisteredContractor(
            created.ContractorId,
            created.FullName,
            created.CompanyName,
            created.Email,
            TaxReference: "pending with finance",
            PaymentAccount: "pending with finance",
            DateOnly.FromDateTime(created.CreatedAt.UtcDateTime),
            Status: "Active")));

    private static bool Matches(RegisteredContractor contractor,
        ContractorLookup lookup) =>
        Same(contractor.Email,
            lookup.Email)
            || (Same(contractor.FullName,
                lookup.FullName) && Same(contractor.CompanyName,
                    lookup.CompanyName));

    private static bool Same(string left,
        string? right) =>
        string.Equals(left,
            right?.Trim(),
            StringComparison.OrdinalIgnoreCase);
}

/// <summary>How the contractor registry simulator behaves.</summary>
public enum ContractorRegistryMode
{
    /// <summary>Answers straight away.</summary>
    Normal,

    /// <summary>Waits for the configured delay before every handoff call, then
    /// answers.</summary>
    Slow,

    /// <summary>Refuses every handoff call. Nothing is created.</summary>
    Unavailable,

    /// <summary>Creates the contractor, then times out as if the answer were
    /// lost on the way back.</summary>
    AmbiguousTimeout
}

/// <summary>A contractor the simulator created, with the key and correlation id
/// it was created under.</summary>
public sealed record SimulatedContractor(string ContractorId,
    string IdempotencyKey,
    Guid CorrelationId,
    string FullName,
    string CompanyName,
    string Email,
    DateTimeOffset CreatedAt);
