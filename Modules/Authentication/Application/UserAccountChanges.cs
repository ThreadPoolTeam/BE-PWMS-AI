using Authentication.Domain;
using Pwms.Persistence;

namespace Authentication.Application;

internal sealed class UserAccountChanges(IIdentityAccounts accounts, IUserDirectory directory, IAdminGuard guard,
    IIdentityAudit audit, IUnitOfWork unit, TimeProvider clock)
{
    public Task<UserView> Execute(Guid id, int version, OperationContext actor, string action, string? reason,
        Func<User, HashSet<string>, DateTimeOffset, CancellationToken, Task<object?>> update, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var grants = await guard.Enter(actor, Access.UserManage, token);
            var user = await guard.TargetUser(id, version, grants, token);
            var before = UserAuditSnapshot.Capture(user);
            var now = clock.GetUtcNow();
            var change = await update(user, grants, now, token);
            user.Touch(now);
            await accounts.Save(token);
            await guard.RequireAdministrator(token);
            await audit.Write(actor, action, "USER", user.Id, token, before,
                new { user = UserAuditSnapshot.Capture(user), change }, reason?.Trim());
            return await directory.Get(user.Id, token);
        }, ct);
}
