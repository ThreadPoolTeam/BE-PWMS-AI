namespace Authentication.Application.Features.ListPermissions;

internal sealed class ListPermissionsHandler(IRoleDirectory directory) : IListPermissions
{
    public Task<PermissionView[]> Execute(CancellationToken ct) => directory.ListPermissions(ct);
}
