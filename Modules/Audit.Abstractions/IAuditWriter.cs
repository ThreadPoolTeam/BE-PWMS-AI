namespace Audit.Abstractions;

public static class AuditPermission
{
    public const string View = "AUDIT_VIEW";
}

public sealed record AuditEntry(
    string Action, string TargetType, Guid? TargetId, Guid? ActorId, string? ActorName,
    string? Ip, string TraceId, bool Succeeded = true, string? Reason = null,
    object? Before = null, object? After = null);

public interface IAuditWriter
{
    Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken);
    Task AppendBatchAsync(IReadOnlyCollection<AuditEntry> entries, CancellationToken cancellationToken);
}
