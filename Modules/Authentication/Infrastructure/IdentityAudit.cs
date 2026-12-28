using Audit.Abstractions;
using Authentication.Application;

namespace Authentication.Infrastructure;

internal sealed class IdentityAudit(IAuditWriter writer) : IIdentityAudit
{
    public Task Write(OperationContext actor, string action, string targetType, Guid? id, CancellationToken ct,
        object? before = null, object? after = null, string? reason = null, bool succeeded = true) =>
        writer.AppendAsync(new AuditEntry(action, targetType, id, actor.UserId, actor.Name, actor.Ip, actor.TraceId,
            succeeded, reason, before, after), ct);

    public Task WriteImportedUsers(OperationContext actor, Guid importId,
        IEnumerable<(Guid Id, string EmployeeCode, Guid[] RoleIds)> users, CancellationToken ct) =>
        writer.AppendBatchAsync(users.Select(user =>
            new AuditEntry("USER_IMPORTED", "USER", user.Id, actor.UserId, actor.Name, actor.Ip, actor.TraceId,
                After: new { importId, user.EmployeeCode, user.RoleIds })).ToArray(), ct);
}
