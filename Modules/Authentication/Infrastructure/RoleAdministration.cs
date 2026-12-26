using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;
using Authentication.Application.Features.ListRoles;
using Authentication.Application.Features.GetRole;
using Authentication.Application.Features.CloneRole;
using Authentication.Application.Features.UpdateRole;
using Authentication.Application.Features.SetRolePermissions;
using Authentication.Application.Features.DeactivateRole;
using Authentication.Application.Features.ActivateRole;
using Authentication.Application.Features.ListPermissions;

namespace Authentication.Infrastructure;

internal sealed class RoleAdministration(IdentityDbContext db, IUnitOfWork unit, IdentityQueries queries,
    AdminGuard guard, IdentityAudit audit) : IListRoles, IGetRole, ICloneRole, IUpdateRole, ISetRolePermissions,
    IDeactivateRole, IActivateRole, IListPermissions
{
    private IQueryable<RoleView> Views(IQueryable<Role> roles) => roles.AsNoTracking().Select(role =>
        new RoleView(role.Id, role.Code, role.Name!, role.Description, role.IsSystem, role.IsActive, role.Version,
            (from grant in db.RolePermissions
             join permission in db.Permissions on grant.PermissionId equals permission.Id
             where grant.RoleId == role.Id
             orderby permission.Code
             select new PermissionView(permission.Id, permission.Code, permission.Group, permission.Name)).ToArray()));

    public async Task<PageResult<RoleView>> Execute(RoleFilter filter, CancellationToken ct)
    {
        var roles = db.Roles.AsNoTracking();
        if (filter.IsActive is { } active) roles = roles.Where(r => r.IsActive == active);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = queries.NormalizeName(filter.Search);
            roles = roles.Where(r => r.Code.Contains(search) || r.NormalizedName!.Contains(search));
        }

        var items = await Views(roles.OrderBy(r => r.Code)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)).ToArrayAsync(ct);
        return new PageResult<RoleView>(items, await roles.CountAsync(ct), filter.Page, filter.PageSize);
    }

    public async Task<RoleView> Execute(Guid id, CancellationToken ct) =>
        await Views(db.Roles.Where(r => r.Id == id)).SingleOrDefaultAsync(ct) ?? throw Errors.NotFound();

    async Task<PermissionView[]> IListPermissions.Execute(CancellationToken ct) =>
        await db.Permissions.AsNoTracking().OrderBy(p => p.Group).ThenBy(p => p.Code)
            .Select(p => new PermissionView(p.Id, p.Code, p.Group, p.Name)).ToArrayAsync(ct);

    public Task<RoleView> Execute(CloneRoleRequest request, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var grants = await guard.Enter(actor, Access.RoleManage, token);
            var source = await Execute(request.SourceRoleId, token);
            AdminGuard.CheckSubset(source.Permissions.Select(p => p.Code), grants);
            var role = new Role
            {
                Id = Guid.CreateVersion7(), Code = queries.NormalizeName(request.Code), Name = request.Name.Trim(),
                NormalizedName = queries.NormalizeName(request.Name), Description = RequestRules.Optional(request.Description)
            };
            db.Roles.Add(role);
            db.RolePermissions.AddRange(source.Permissions.Select(p => new RolePermission(role.Id, p.Id)));
            await db.SaveChangesAsync(token);
            var created = await Execute(role.Id, token);
            await audit.Write(actor, "ROLE_CLONED", "ROLE", role.Id, token,
                after: new { request.SourceRoleId, role = created });
            return created;
        }, ct);

    public Task<RoleView> Execute(Guid id, UpdateRoleRequest request, OperationContext actor, CancellationToken ct) =>
        Mutate(id, request.Version, actor, "ROLE_UPDATED", null, (role, _, _) =>
        {
            role.Name = request.Name.Trim();
            role.NormalizedName = queries.NormalizeName(request.Name);
            role.Description = RequestRules.Optional(request.Description);
            return Task.CompletedTask;
        }, ct);

    public Task<RoleView> Execute(Guid id, SetRolePermissionsRequest request, OperationContext actor, CancellationToken ct) =>
        Mutate(id, request.Version, actor, "ROLE_PERMISSIONS_CHANGED", null, async (role, grants, token) =>
        {
            var selected = await db.Permissions.AsNoTracking().Where(p => request.PermissionIds.Contains(p.Id))
                .Select(p => p.Code).ToArrayAsync(token);
            if (selected.Length != request.PermissionIds.Length)
                throw new AppException(422, IdentityCodes.InvalidPermission, "Có quyền chưa được định nghĩa");
            AdminGuard.CheckSubset(selected, grants);

            var previous = await db.RolePermissions.Where(p => p.RoleId == role.Id).ToArrayAsync(token);
            db.RolePermissions.RemoveRange(previous.Where(p => !request.PermissionIds.Contains(p.PermissionId)));
            db.RolePermissions.AddRange(request.PermissionIds.Except(previous.Select(p => p.PermissionId))
                .Select(permission => new RolePermission(role.Id, permission)));
        }, ct);

    Task<RoleView> IDeactivateRole.Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        Mutate(id, request.Version, actor, "ROLE_DEACTIVATED", request.Reason, (role, _, _) =>
        {
            if (role.IsSystem) throw new AppException(409, IdentityCodes.SystemRole, "Không thể ngưng vai trò hệ thống");
            role.IsActive = false;
            return Task.CompletedTask;
        }, ct);

    Task<RoleView> IActivateRole.Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        Mutate(id, request.Version, actor, "ROLE_ACTIVATED", request.Reason, (role, _, _) =>
        {
            role.IsActive = true;
            return Task.CompletedTask;
        }, ct);

    private Task<RoleView> Mutate(Guid id, int version, OperationContext actor, string action, string? reason,
        Func<Role, HashSet<string>, CancellationToken, Task> change, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var grants = await guard.Enter(actor, Access.RoleManage, token);
            var role = await db.Roles.SingleOrDefaultAsync(r => r.Id == id, token) ?? throw Errors.NotFound();
            if (role.Version != version) throw Errors.StaleVersion();
            var before = await Execute(id, token);
            AdminGuard.CheckSubset(before.Permissions.Select(p => p.Code), grants);

            await change(role, grants, token);
            role.Version++;
            await db.SaveChangesAsync(token);
            await guard.RequireAdministrator(token);

            var current = await Execute(id, token);
            await audit.Write(actor, action, "ROLE", id, token, before, current, reason?.Trim());
            return current;
        }, ct);
}
