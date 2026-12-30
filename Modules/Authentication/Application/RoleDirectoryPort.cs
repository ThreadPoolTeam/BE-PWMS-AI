using Authentication.Application.Features.ListRoles;
using Authentication.Domain;

namespace Authentication.Application;

internal interface IRoleDirectory
{
    Task<PageResult<RoleView>> Search(RoleFilter filter, bool withMembers, CancellationToken ct);
    Task<RoleView> Get(Guid id, CancellationToken ct);
    Task<Role?> Find(Guid id, CancellationToken ct);
    Task<PermissionView[]> ListPermissions(CancellationToken ct);
    Task<string[]> PermissionCodes(Guid[] permissionIds, CancellationToken ct);
    void Add(Role role);
    void AddPermissions(Guid roleId, IEnumerable<Guid> permissionIds);
    Task ReplacePermissions(Guid roleId, Guid[] permissionIds, CancellationToken ct);
}
