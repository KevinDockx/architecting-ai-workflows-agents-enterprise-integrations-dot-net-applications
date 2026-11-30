namespace NorthglassOnboarding.Application.Outbox;

/// <summary>
/// The outbox shares the unit of work of whatever produced the message. <see
/// cref="Add"/>
/// never saves, so the state change and the message are committed by one
/// SaveChanges.
/// </summary>
public interface IOutbox
{
    void Add(OutboxMessage message);

    Task<IReadOnlyList<Guid>> ListDueAsync(DateTimeOffset now,
        CancellationToken cancellationToken = default);

    Task<OutboxMessage?> FindAsync(Guid id,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OutboxMessage>> ListByCorrelationIdAsync(Guid correlationId,
        CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
