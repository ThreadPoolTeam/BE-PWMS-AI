namespace Authentication.Application.Features.ListSecurityRevisions;

internal sealed class ListSecurityRevisionsHandler(ISettingsRevisions revisions) : IListSecurityRevisions
{
    public async Task<PageResult<SettingView>> Execute(RevisionFilter filter, CancellationToken ct)
    {
        var result = await revisions.List(filter, ct);
        return new PageResult<SettingView>(result.Items.Select(SecurityRevision.View).ToArray(), result.Total,
            filter.Page, filter.PageSize);
    }
}
