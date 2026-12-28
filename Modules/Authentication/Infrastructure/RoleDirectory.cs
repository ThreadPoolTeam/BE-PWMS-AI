using Authentication.Application;
using Authentication.Application.Features.ListRoles;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure;

internal sealed class RoleDirectory(IdentityDbContext db, IdentityQueries queries) : IRoleDirectory
{
    private IQueryable<RoleView> Views(IQueryable<Role> roles) => roles.AsNoTracking().Select(role =>
        new RoleView(role.Id, role.Code, role.Name!, role.Description, role.IsSystem, role.IsActive, role.Version,
            (from grant in db.RolePermissions
             join permission in db.Permissions on grant.PermissionId equals permission.Id
             where grant.RoleId == role.Id
             orderby permission.Code
             select new PermissionView(permission.Id, permission.Code, permission.Group, permission.Name)).ToArray()));

    public async Task<PageResult<RoleView>> Search(RoleFilter filter, CancellationToken ct)
    {
        var roles = db.Roles.AsNoTracking();
        if (filter.IsActive is { } active) roles = roles.Where(r => r.IsActive == active);
        if (filter.IsSystem is { } system) roles = roles.Where(r => r.IsSystem == system);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = queries.NormalizeName(filter.Search);
            roles = roles.Where(r => r.Code.Contains(search) || r.NormalizedName!.Contains(search));
        }

        var items = await Views(roles.OrderBy(r => r.Code)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)).ToArrayAsync(ct);
        return new PageResult<RoleView>(items, await roles.CountAsync(ct), filter.Page, filter.PageSize);
    }

    public async Task<RoleView> Get(Guid id, CancellationToken ct) =>
        await Views(db.Roles.Where(r => r.Id == id)).SingleOrDefaultAsync(ct) ?? throw Errors.NotFound();

    public async Task<PermissionView[]> ListPermissions(CancellationToken ct) =>
        await db.Permissions.AsNoTracking().OrderBy(p => p.Group).ThenBy(p => p.Code)
            .Select(p => new PermissionView(p.Id, p.Code, p.Group, p.Name)).ToArrayAsync(ct);

    public Task<Role?> Find(Guid id, CancellationToken ct) => db.Roles.SingleOrDefaultAsync(r => r.Id == id, ct);

    public Task<string[]> PermissionCodes(Guid[] permissionIds, CancellationToken ct) =>
        db.Permissions.AsNoTracking().Where(p => permissionIds.Contains(p.Id)).Select(p => p.Code).ToArrayAsync(ct);

    public void Add(Role role) => db.Roles.Add(role);

    public void AddPermissions(Guid roleId, IEnumerable<Guid> permissionIds) =>
        db.RolePermissions.AddRange(permissionIds.Select(permission => new RolePermission(roleId, permission)));

    public async Task ReplacePermissions(Guid roleId, Guid[] permissionIds, CancellationToken ct)
    {
        var previous = await db.RolePermissions.Where(p => p.RoleId == roleId).ToArrayAsync(ct);
        db.RolePermissions.RemoveRange(previous.Where(p => !permissionIds.Contains(p.PermissionId)));
        AddPermissions(roleId, permissionIds.Except(previous.Select(p => p.PermissionId)));
    }
}
