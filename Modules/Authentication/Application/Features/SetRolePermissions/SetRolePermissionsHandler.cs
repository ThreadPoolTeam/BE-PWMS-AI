using BuildingBlocks.Exceptions;

namespace Authentication.Application.Features.SetRolePermissions;

internal sealed class SetRolePermissionsHandler(RoleChanges changes, IRoleDirectory directory) : ISetRolePermissions
{
    public Task<RoleView> Execute(Guid id, SetRolePermissionsRequest request, OperationContext actor, CancellationToken ct) =>
        changes.Execute(id, request.Version, actor, "ROLE_PERMISSIONS_CHANGED", null, async (role, grants, token) =>
        {
            var selected = await directory.PermissionCodes(request.PermissionIds, token);
            if (selected.Length != request.PermissionIds.Length)
                throw new AppException(422, IdentityCodes.InvalidPermission, "Có quyền chưa được định nghĩa");
            PermissionSubset.Require(selected, grants);

            // Administrators can only grant permissions they hold, so one removed here could never be granted again.
            if (role.Code == Access.SystemAdmin &&
                (await directory.Get(role.Id, token)).Permissions.Any(p => !request.PermissionIds.Contains(p.Id)))
                throw new AppException(409, IdentityCodes.SystemRole, "Không thể bỏ quyền của vai trò quản trị viên hệ thống");

            await directory.ReplacePermissions(role.Id, request.PermissionIds, token);
        }, ct);
}
