namespace Pwms.Persistence.Outbox;

public enum OutboxDestination { Mongo, Inbox, SignalR, Export, Mail }

public enum OutboxState { Pending, Leased, Sent, Dead, Skipped }

/// <summary>An event waiting for delivery. Each destination has its own row, lease and retry count.</summary>
public sealed class OutboxMessage
{
    public Guid EventId { get; init; }
    public OutboxDestination Destination { get; init; }
    public required string EventType { get; init; }
    public OutboxState State { get; set; }
    public required string Payload { get; init; }
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
}
