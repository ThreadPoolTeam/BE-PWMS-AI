namespace Authentication.Application.Features.UpdateRole;

internal sealed class UpdateRoleHandler(RoleChanges changes, IIdentityAccounts accounts) : IUpdateRole
{
    public Task<RoleView> Execute(Guid id, UpdateRoleRequest request, OperationContext actor, CancellationToken ct) =>
        changes.Execute(id, request.Version, actor, "ROLE_UPDATED", null, (role, _, _) =>
        {
            role.Name = request.Name.Trim();
            role.NormalizedName = accounts.NormalizeName(request.Name);
            role.Description = RequestRules.Optional(request.Description);
            return Task.CompletedTask;
        }, ct);
}
