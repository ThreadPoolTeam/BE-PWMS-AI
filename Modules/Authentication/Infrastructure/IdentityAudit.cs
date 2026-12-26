using Audit.Abstractions;
using Authentication.Application;

namespace Authentication.Infrastructure;

internal sealed class IdentityAudit(IAuditWriter writer)
{
    public Task Write(OperationContext actor, string action, string targetType, Guid? id, CancellationToken ct,
        object? before = null, object? after = null, string? reason = null, bool succeeded = true) =>
        writer.AppendAsync(new AuditEntry(action, targetType, id, actor.UserId, actor.Name, actor.Ip, actor.TraceId,
            succeeded, reason, before, after), ct);
}
