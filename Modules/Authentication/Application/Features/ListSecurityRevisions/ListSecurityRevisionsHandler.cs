namespace Authentication.Application.Features.ListSecurityRevisions;

internal sealed class ListSecurityRevisionsHandler(ISettingsRevisions revisions) : IListSecurityRevisions
{
    public async Task<PageResult<SettingView>> Execute(int page, int pageSize, CancellationToken ct)
    {
        var result = await revisions.List(page, pageSize, ct);
        return new PageResult<SettingView>(result.Items.Select(SecurityRevision.View).ToArray(), result.Total, page, pageSize);
    }
}
