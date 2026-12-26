using Audit.Abstractions;
namespace Audit.Application.Features.ExportAuditEvents;

public interface IExportAuditEvents
{
    Task<byte[]> Execute(AuditFilter filter, AuditEntry actor, CancellationToken ct);
}
