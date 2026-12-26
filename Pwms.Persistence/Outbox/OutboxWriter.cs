using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Pwms.Persistence.Outbox;

public interface IOutbox
{
    /// <summary>
    /// Stores an event in the current transaction. Must be called inside <see cref="IUnitOfWork.ExecuteAsync{T}"/>,
    /// otherwise the event could be saved while the business change is not.
    /// </summary>
    Task AddAsync(Guid eventId, OutboxDestination destination, string eventType, object payload, CancellationToken cancellationToken);
}

internal sealed class OutboxWriter(InfraDbContext db, TimeProvider clock) : IOutbox
{
    public async Task AddAsync(Guid eventId, OutboxDestination destination, string eventType, object payload, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Outbox events must be added inside IUnitOfWork.ExecuteAsync.");
        }

        var now = clock.GetUtcNow();
        db.Outbox.Add(new OutboxMessage
        {
            EventId = eventId,
            Destination = destination,
            EventType = eventType,
            Payload = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
            NextAttemptAt = now,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}
