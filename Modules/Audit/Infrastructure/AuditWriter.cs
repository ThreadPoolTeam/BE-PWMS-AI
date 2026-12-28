using System.Text.Json;
using Audit.Abstractions;
using Audit.Domain;
using Audit.Infrastructure.Configurations;

namespace Audit.Infrastructure;

internal sealed class AuditWriter(AuditDbContext db, TimeProvider clock) : IAuditWriter
{
    public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken) => AppendBatchAsync([entry], cancellationToken);

    public async Task AppendBatchAsync(IReadOnlyCollection<AuditEntry> entries, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Audit events require a unit of work.");

        var now = clock.GetUtcNow();
        db.Events.AddRange(entries.Select(entry => new AuditEvent
        {
            OccurredAt = now,
            Action = entry.Action,
            TargetType = entry.TargetType,
            TargetId = entry.TargetId,
            ActorId = entry.ActorId,
            ActorName = entry.ActorName,
            Ip = entry.Ip,
            TraceId = entry.TraceId,
            Succeeded = entry.Succeeded,
            Reason = entry.Reason,
            BeforeJson = entry.Before is null ? null : JsonSerializer.Serialize(entry.Before, JsonSerializerOptions.Web),
            AfterJson = entry.After is null ? null : JsonSerializer.Serialize(entry.After, JsonSerializerOptions.Web),
        }));
        await db.SaveChangesAsync(cancellationToken);
    }
}
