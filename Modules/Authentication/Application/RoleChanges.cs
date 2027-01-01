using Authentication.Domain;
using Pwms.Persistence;

namespace Authentication.Application;

internal sealed class RoleChanges(IRoleDirectory directory, IIdentityAccounts accounts, IAdminGuard guard,
    IIdentityAudit audit, AdministratorChanges administrators, IUnitOfWork unit)
{
    public Task<RoleView> Execute(Guid id, int version, OperationContext actor, string action, string? reason,
        Func<Role, HashSet<string>, CancellationToken, Task> change, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var grants = await guard.Enter(actor, Access.RoleManage, token);
            var role = await directory.Find(id, token) ?? throw Errors.NotFound();
            if (role.Version != version) throw Errors.StaleVersion();
            var before = await directory.Get(id, token);
            PermissionSubset.Require(before.Permissions.Select(p => p.Code), grants);

            var administratorsBefore = await administrators.Snapshot(token);
            await change(role, grants, token);
            role.Version++;
            await accounts.Save(token);
            await guard.RequireAdministrator(token);

            var current = await directory.Get(id, token);
            await audit.Write(actor, action, "ROLE", id, token, before, current, reason?.Trim());
            await administrators.Report(administratorsBefore, actor, token);
            return current;
        }, ct);
}
