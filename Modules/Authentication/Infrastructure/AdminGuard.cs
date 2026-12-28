using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure;

internal sealed class AdminGuard(IdentityDbContext db, IdentityQueries queries, TimeProvider clock) : IAdminGuard
{
    public async Task<HashSet<string>> Enter(OperationContext actor, string requiredPermission, CancellationToken ct)
    {
        await queries.LockAdministration(ct);
        var user = await queries.RequireActor(actor, clock.GetUtcNow(), ct);
        var grants = (await queries.UserPermissions(user.Id, ct)).ToHashSet(StringComparer.Ordinal);
        if (!user.EmailConfirmed || !grants.Contains(requiredPermission))
            throw Errors.Forbidden();
        return grants;
    }

    public async Task<User> TargetUser(Guid id, int version, HashSet<string> grants, CancellationToken ct)
    {
        var user = await queries.LockUser(id, ct) ?? throw Errors.NotFound();
        if (user.Version != version) throw Errors.StaleVersion();

        // A suspended role can be restored later, so privileged dormant assignments still constrain account administration.
        PermissionSubset.RequireAccount(await queries.UserPermissions(id, ct, includeInactive: true), grants);
        return user;
    }

    private IQueryable<Permission> RolePermissions(Guid[] roleIds) =>
        from grant in db.RolePermissions.AsNoTracking()
        join permission in db.Permissions.AsNoTracking() on grant.PermissionId equals permission.Id
        where roleIds.Contains(grant.RoleId)
        select permission;

    public async Task CheckRoles(Guid[] roleIds, HashSet<string> grants, bool ownAccount, CancellationToken ct)
    {
        if (await db.Roles.CountAsync(r => roleIds.Contains(r.Id) && r.IsActive, ct) != roleIds.Length)
            throw new BuildingBlocks.Exceptions.AppException(422, IdentityCodes.InvalidRole, "Vai trò không tồn tại hoặc đã ngưng");

        var permissions = await RolePermissions(roleIds).Select(p => p.Code).Distinct().ToArrayAsync(ct);

        // Nobody may give themselves a permission they do not already hold.
        if (ownAccount) PermissionSubset.Require(permissions, grants);
        else PermissionSubset.RequireAccount(permissions, grants);
    }

    public async Task RequireAdministrator(CancellationToken ct)
    {
        if (!await queries.HasAdministrator(ct)) throw Errors.LastAdmin();
    }
}
