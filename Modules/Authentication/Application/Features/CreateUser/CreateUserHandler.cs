using Pwms.Persistence;

namespace Authentication.Application.Features.CreateUser;

internal sealed class CreateUserHandler(IIdentityAccounts accounts, IUserDirectory directory, IUserMemberships memberships,
    IAdminGuard guard, IAccountInvitations invitations, IIdentityAudit audit, AdministratorChanges administrators, IUnitOfWork unit, TimeProvider clock) : ICreateUser
{
    public Task<UserView> Execute(CreateUserRequest request, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var grants = await guard.Enter(actor, Access.UserManage, token);
            await guard.CheckRoles(request.RoleIds, grants, ownAccount: false, token);
            var administratorsBefore = await administrators.Snapshot(token);
            var user = directory.New(request.Email, request.EmployeeCode, request.FullName,
                request.Department, request.PhoneNumber, request.IsActive, clock.GetUtcNow());
            await directory.CheckDuplicateIdentifiers(user, token);
            memberships.Add(user.Id, request.RoleIds);
            await accounts.Save(token);

            if (user.IsActive) await invitations.Enqueue(user, null, actor, token);
            await audit.Write(actor, "USER_CREATED", "USER", user.Id, token,
                after: new { user = UserAuditSnapshot.Capture(user), request.RoleIds });
            await administrators.Report(administratorsBefore, actor, token);
            return await directory.Get(user.Id, token);
        }, ct);
}
