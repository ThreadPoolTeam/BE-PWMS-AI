namespace Authentication.Application.Features.ListSecurityRevisions;

public interface IListSecurityRevisions
{
    Task<PageResult<SettingView>> Execute(int page, int pageSize, CancellationToken ct);
}
