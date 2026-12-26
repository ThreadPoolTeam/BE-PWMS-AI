namespace Authentication.Application.Features.ListPermissions;

public interface IListPermissions
{
    Task<PermissionView[]> Execute(CancellationToken ct);
}
