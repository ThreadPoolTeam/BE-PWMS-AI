namespace Audit.Application.Features.ListAuditEvents;

internal sealed class ListAuditEventsHandler(IAuditReadStore store, TimeProvider clock) : IListAuditEvents
{
    public Task<AuditPage> Execute(AuditListQuery filter, CancellationToken ct) =>
        store.List(AuditWindow.FromFilter(filter, clock), filter.Page, filter.PageSize, ct);
}
