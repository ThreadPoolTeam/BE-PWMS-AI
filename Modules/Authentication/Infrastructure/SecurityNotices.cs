using Authentication.Application;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

/// <summary>Queues mails that only inform. The text is complete when queued, because the account may change before delivery.</summary>
internal sealed class SecurityNotices(IOutbox outbox) : ISecurityNotices
{
    public const string EventType = "SECURITY_NOTICE";

    public Task Send(IReadOnlyCollection<MailNotice> notices, CancellationToken ct) => notices.Count == 0 ? Task.CompletedTask
        : outbox.AddBatchAsync([.. notices.Select(notice =>
            new OutboxEvent(Guid.CreateVersion7(), OutboxDestination.Mail, EventType, notice))], ct);
}
