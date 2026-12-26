using Authentication.Application;
using Authentication.Application.Features.CreateAdmin;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

internal sealed class CreateAdminHandler(IdentityDbContext db, IdentityQueries queries, IUnitOfWork unit,
    UserDirectory directory, Passwords passwords, IdentityAudit audit, TimeProvider clock)
{
    public Task<string> Execute(CreateAdminRequest request, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            await queries.LockAdministration(token);
            var systemRole = await db.Roles.AsNoTracking().SingleAsync(r => r.Code == Access.SystemAdmin, token);
            if (await queries.HasAdministrator(token) || await db.UserRoles.AnyAsync(r => r.RoleId == systemRole.Id, token))
                throw new AppException(409, IdentityCodes.BootstrapExists, "Hệ thống đã có quản trị viên");

            var user = directory.New(request.UserName, request.Email, request.EmployeeCode, request.FullName,
                request.Department, null, true, clock.GetUtcNow());
            user.EmailConfirmed = true;
            var password = passwords.IssueTemporary(user, await queries.Policy(token), user.CreatedAt);
            user.TemporaryPasswordExpiresAt = null;
            db.UserRoles.Add(new UserRole(user.Id, systemRole.Id));
            await db.SaveChangesAsync(token);

            var actor = new OperationContext(null, null, null, null, null, Guid.CreateVersion7().ToString("N"));
            await audit.Write(actor, "ADMIN_BOOTSTRAPPED", "USER", user.Id, token,
                after: new { user = UserDirectory.Snapshot(user), role = systemRole.Code });
            return password;
        }, ct);
}
