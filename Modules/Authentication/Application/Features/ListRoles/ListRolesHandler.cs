namespace Authentication.Application.Features.ListRoles;

internal sealed class ListRolesHandler(IRoleDirectory directory) : IListRoles
{
    public Task<PageResult<RoleView>> Execute(RoleFilter filter, CancellationToken ct) => directory.Search(filter, ct);
}
