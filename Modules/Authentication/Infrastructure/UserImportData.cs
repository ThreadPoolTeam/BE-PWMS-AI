using Authentication.Application.Features.ImportUsers;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure;

internal sealed class UserImportData(IdentityDbContext db) : IUserImportData
{
    public Task<ImportRole[]> ReadActiveRoles(CancellationToken ct) =>
        db.Roles.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.Code)
            .Select(r => new ImportRole(r.Id, r.Code, r.Name!,
                (from entry in db.RolePermissions
                 join permission in db.Permissions on entry.PermissionId equals permission.Id
                 where entry.RoleId == r.Id
                 select permission.Code).ToArray())).ToArrayAsync(ct);

    public Task<ExistingIdentity[]> FindExisting(string[] codes, string[] names, string[] emails, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(u => codes.Contains(u.NormalizedEmployeeCode) ||
                names.Contains(u.NormalizedUserName!) || emails.Contains(u.NormalizedEmail!))
            .Select(u => new ExistingIdentity(u.NormalizedEmployeeCode, u.NormalizedUserName!, u.NormalizedEmail!)).ToArrayAsync(ct);

    public Task<UserImport?> Find(Guid id, CancellationToken ct) =>
        db.Imports.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct);

    public Task<InvitationStatus[]> InvitationsFor(Guid id, CancellationToken ct) =>
        (from invitation in db.Invitations.AsNoTracking()
         join user in db.Users.AsNoTracking() on invitation.UserId equals user.Id
         where invitation.ImportId == id
         orderby user.EmployeeCode
         select new InvitationStatus(invitation.Status, invitation.Attempts, user.EmployeeCode, user.FullName)).ToArrayAsync(ct);

    public void Add(UserImport batch) => db.Imports.Add(batch);
}
