namespace Authentication.Application.Features.AssignUserRoles;

internal sealed class AssignUserRolesHandler(UserAccountChanges changes, IAdminGuard guard, IUserMemberships memberships)
    : IAssignUserRoles
{
    public Task<UserView> Execute(Guid id, AssignUserRolesRequest request, OperationContext actor, CancellationToken ct) =>
        changes.Execute(id, request.Version, actor, "USER_ROLES_CHANGED", request.Reason, async (user, grants, _, token) =>
        {
            await guard.CheckRoles(request.RoleIds, grants, ownAccount: user.Id == actor.UserId, token);
            var prior = await memberships.Replace(user.Id, request.RoleIds, token);
            return new { beforeRoleIds = prior, afterRoleIds = request.RoleIds };
        }, ct);
}
