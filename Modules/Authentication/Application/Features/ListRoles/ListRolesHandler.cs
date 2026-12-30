namespace Authentication.Application.Features.ListRoles;

internal sealed class ListRolesHandler(IRoleDirectory directory, IIdentityAccounts accounts) : IListRoles
{
    public async Task<PageResult<RoleView>> Execute(RoleFilter filter, OperationContext actor, CancellationToken ct)
    {
        // Names belong to the accounts, so managing roles alone shows only how many people hold each role.
        var permissions = await accounts.UserPermissions(actor.UserId!.Value, ct);
        return await directory.Search(filter, permissions.Contains(Access.UserManage), ct);
    }
}
