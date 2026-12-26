namespace Audit.Application.Features.GetAuditEvent;

public interface IGetAuditEvent
{
    Task<AuditEventDetail> Execute(Guid id, CancellationToken ct);
}
