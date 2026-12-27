using Authentication.Application;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

internal sealed class EmailChangeNotice(IOutbox outbox) : IEmailChangeNotice
{
    public const string EventType = "EMAIL_CHANGED";

    public Task Enqueue(Guid userId, string priorEmail, OperationContext actor, CancellationToken ct) =>
        outbox.AddAsync(Guid.CreateVersion7(), OutboxDestination.Mail, EventType,
            new EmailChangedMessage(userId, priorEmail, actor.TraceId), ct);
}

// The account no longer holds the previous address, so the request has to carry it.
internal sealed record EmailChangedMessage(Guid UserId, string Email, string TraceId);
