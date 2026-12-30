using BuildingBlocks.Web;

namespace Audit.Application.Features.ListAuditEvents;

internal sealed class ListAuditEventsHandler(IAuditReadStore store, TimeProvider clock) : IListAuditEvents
{
    public Task<AuditPage> Execute(AuditListQuery filter, CancellationToken ct) =>
        store.List(AuditWindow.FromFilter(filter, clock),
            SortRequest.Parse(filter.Sort) is { Field: null } or { Descending: true }, filter.Page, filter.PageSize, ct);
}
