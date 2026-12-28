namespace Audit.Application.Features.ListAuditEvents;

public interface IListAuditEvents
{
    Task<AuditPage> Execute(AuditListQuery filter, CancellationToken ct);
}
