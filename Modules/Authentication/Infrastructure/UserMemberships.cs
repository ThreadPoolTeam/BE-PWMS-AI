using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure;

internal sealed class UserMemberships(IdentityDbContext db) : IUserMemberships
{
    public void Add(Guid userId, IEnumerable<Guid> roleIds) =>
        db.UserRoles.AddRange(roleIds.Select(roleId => new UserRole(userId, roleId)));

    public async Task<Guid[]> Replace(Guid userId, Guid[] roleIds, CancellationToken ct)
    {
        var prior = await db.UserRoles.Where(r => r.UserId == userId).ToArrayAsync(ct);
        db.UserRoles.RemoveRange(prior.Where(r => !roleIds.Contains(r.RoleId)));
        Add(userId, roleIds.Except(prior.Select(r => r.RoleId)));
        return prior.Select(r => r.RoleId).ToArray();
    }

    public Task<Guid> BootstrapRole(CancellationToken ct) => db.Roles.AsNoTracking().Where(r => r.Code == Access.SystemAdmin)
        .Select(r => r.Id).SingleAsync(ct);

    public Task<bool> HasMembers(Guid roleId, CancellationToken ct) => db.UserRoles.AnyAsync(r => r.RoleId == roleId, ct);
}
