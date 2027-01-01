using BuildingBlocks.Exceptions;
using Pwms.Persistence;

namespace Authentication.Application.Features.CreateAdmin;

internal sealed class CreateAdminHandler(IIdentityAccounts accounts, IUserMemberships memberships, IUnitOfWork unit,
    IUserDirectory directory, IIdentityPasswords passwords, IIdentityAudit audit, AdministratorChanges administrators, TimeProvider clock)
{
    public Task Execute(CreateAdminRequest request, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            await accounts.LockAdministration(token);
            var systemRole = await memberships.BootstrapRole(token);
            if (await accounts.HasAdministrator(token) || await memberships.HasMembers(systemRole, token))
                throw new AppException(409, IdentityCodes.BootstrapExists, "Hệ thống đã có quản trị viên");

            var administratorsBefore = await administrators.Snapshot(token);
            var user = directory.New(request.Email, request.EmployeeCode, request.FullName,
                request.Department, null, true, clock.GetUtcNow());
            user.EmailConfirmed = true;
            user.ActivatedAt = user.CreatedAt;
            await passwords.Change(user, request.Password, request.ConfirmPassword, await accounts.Policy(token), user.CreatedAt, token);
            memberships.Add(user.Id, [systemRole]);
            await accounts.Save(token);

            var actor = new OperationContext(null, null, null, null, null, Guid.CreateVersion7().ToString("N"));
            await audit.Write(actor, "ADMIN_BOOTSTRAPPED", "USER", user.Id, token,
                after: new { user = UserAuditSnapshot.Capture(user), role = Access.SystemAdmin });
            await administrators.Report(administratorsBefore, actor, token);
            return true;
        }, ct);
}
