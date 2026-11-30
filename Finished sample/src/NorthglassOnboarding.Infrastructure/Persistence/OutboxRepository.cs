using Microsoft.EntityFrameworkCore;
using NorthglassOnboarding.Application.Outbox;

namespace NorthglassOnboarding.Infrastructure.Persistence;

/// <summary>
/// The outbox lives in the onboarding database and uses the same context as the
/// case
/// repository, which is what puts a case change and its message in one
/// transaction.
/// </summary>
internal sealed class OutboxRepository(OnboardingDbContext context) : IOutbox
{
    public void Add(OutboxMessage message) => context.OutboxMessages.Add(message);

    public async Task<IReadOnlyList<Guid>> ListDueAsync(DateTimeOffset now,
        CancellationToken cancellationToken = default) =>
        await context.OutboxMessages
            .AsNoTracking()
            .Where(message => message.State == OutboxMessageState.Pending
                    && message.NextAttemptAt <= now)
            .OrderBy(message => message.CreatedAt)
            .Select(message => message.Id)
            .ToListAsync(cancellationToken);

    public Task<OutboxMessage?> FindAsync(Guid id,
        CancellationToken cancellationToken = default) =>
        context.OutboxMessages.FirstOrDefaultAsync(message => message.Id == id,
            cancellationToken);

    public async Task<IReadOnlyList<OutboxMessage>> ListByCorrelationIdAsync(Guid correlationId,
        CancellationToken cancellationToken = default) =>
        await context.OutboxMessages
            .AsNoTracking()
            .Where(message => message.CorrelationId == correlationId)
            .OrderBy(message => message.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        context.SaveChangesAsync(cancellationToken);
}
