using Authentication.Domain;
using Pwms.Persistence;

namespace Authentication.Application.Features.CloneRole;

internal sealed class CloneRoleHandler(IRoleDirectory directory, IIdentityAccounts accounts, IAdminGuard guard,
    IIdentityAudit audit, IUnitOfWork unit) : ICloneRole
{
    public Task<RoleView> Execute(CloneRoleRequest request, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var grants = await guard.Enter(actor, Access.RoleManage, token);
            var source = await directory.Get(request.SourceRoleId, token);
            PermissionSubset.Require(source.Permissions.Select(p => p.Code), grants);
            var role = new Role
            {
                Id = Guid.CreateVersion7(), Code = accounts.NormalizeName(request.Code), Name = request.Name.Trim(),
                NormalizedName = accounts.NormalizeName(request.Name), Description = RequestRules.Optional(request.Description)
            };
            directory.Add(role);
            directory.AddPermissions(role.Id, source.Permissions.Select(p => p.Id));
            await accounts.Save(token);
            var created = await directory.Get(role.Id, token);
            await audit.Write(actor, "ROLE_CLONED", "ROLE", role.Id, token,
                after: new { request.SourceRoleId, role = created });
            return created;
        }, ct);
}
