using Authentication.Domain;

namespace Authentication.Application;

internal interface IAdminGuard
{
    Task<HashSet<string>> Enter(OperationContext actor, string requiredPermission, CancellationToken ct);
    Task<User> TargetUser(Guid id, int version, HashSet<string> grants, CancellationToken ct);
    Task CheckRoles(Guid[] roleIds, HashSet<string> grants, bool ownAccount, CancellationToken ct);
    Task RequireAdministrator(CancellationToken ct);
}

internal static class PermissionSubset
{
    public static void Require(IEnumerable<string> permissions, HashSet<string> grants)
    {
        if (!grants.IsSupersetOf(permissions)) throw Errors.Forbidden();
    }

    // Account administration is limited by administrative permissions only, so an administrator can manage
    // someone who holds a business permission without holding it too.
    public static bool CoversAccount(IEnumerable<string> permissions, HashSet<string> grants) =>
        grants.IsSupersetOf(permissions.Intersect(Access.AdministrativePermissions));

    public static void RequireAccount(IEnumerable<string> permissions, HashSet<string> grants)
    {
        if (!CoversAccount(permissions, grants)) throw Errors.Forbidden();
    }
}

internal interface IUserMemberships
{
    void Add(Guid userId, IEnumerable<Guid> roleIds);
    Task<Guid[]> Replace(Guid userId, Guid[] roleIds, CancellationToken ct);
    Task<Guid> BootstrapRole(CancellationToken ct);
    Task<bool> HasMembers(Guid roleId, CancellationToken ct);
}

internal interface IEmailChangeNotice
{
    Task Enqueue(Guid userId, string priorEmail, OperationContext actor, CancellationToken ct);
}

internal interface IAccountInvitations
{
    Task Enqueue(User user, Guid? importId, OperationContext actor, CancellationToken ct);
    Task EnqueueNewBatch(IReadOnlyCollection<User> users, Guid importId, OperationContext actor, CancellationToken ct);
    Task CancelPending(Guid userId, CancellationToken ct);
    Task<bool> IsCoolingDown(Guid userId, DateTimeOffset now, CancellationToken ct);
}
