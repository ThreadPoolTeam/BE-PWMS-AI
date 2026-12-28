using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Pwms.Persistence.Outbox;

public sealed record OutboxEvent(Guid Id, OutboxDestination Destination, string Type, object Payload);

public interface IOutbox
{
    /// <summary>Stores an event inside the current unit of work.</summary>
    Task AddAsync(Guid eventId, OutboxDestination destination, string eventType, object payload, CancellationToken cancellationToken);

    /// <summary>Stores a batch of events in the same transaction as their business changes.</summary>
    Task AddBatchAsync(IReadOnlyCollection<OutboxEvent> events, CancellationToken cancellationToken);
}

internal sealed class OutboxWriter(InfraDbContext db, TimeProvider clock) : IOutbox
{
    public Task AddAsync(Guid eventId, OutboxDestination destination, string eventType, object payload, CancellationToken cancellationToken) =>
        AddBatchAsync([new OutboxEvent(eventId, destination, eventType, payload)], cancellationToken);

    public async Task AddBatchAsync(IReadOnlyCollection<OutboxEvent> events, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Outbox events must be added inside IUnitOfWork.ExecuteAsync.");

        var now = clock.GetUtcNow();
        db.Outbox.AddRange(events.Select(message => new OutboxMessage
        {
            EventId = message.Id,
            Destination = message.Destination,
            EventType = message.Type,
            Payload = JsonSerializer.Serialize(message.Payload, JsonSerializerOptions.Web),
            NextAttemptAt = now,
            CreatedAt = now,
        }));
        await db.SaveChangesAsync(cancellationToken);
    }
}
