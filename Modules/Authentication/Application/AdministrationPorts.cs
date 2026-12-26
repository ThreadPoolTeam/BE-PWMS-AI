using Authentication.Domain;

namespace Authentication.Application;

internal interface IAdminGuard
{
    Task<HashSet<string>> Enter(OperationContext actor, string requiredPermission, CancellationToken ct);
    Task<User> TargetUser(Guid id, int version, HashSet<string> grants, CancellationToken ct);
    Task CheckRoles(Guid[] roleIds, HashSet<string> grants, CancellationToken ct);
    Task RequireAdministrator(CancellationToken ct);
}

internal static class PermissionSubset
{
    public static void Require(IEnumerable<string> permissions, HashSet<string> grants)
    {
        if (!grants.IsSupersetOf(permissions)) throw Errors.Forbidden();
    }
}

internal interface IUserMemberships
{
    void Add(Guid userId, IEnumerable<Guid> roleIds);
    Task<Guid[]> Replace(Guid userId, Guid[] roleIds, CancellationToken ct);
    Task<Guid> BootstrapRole(CancellationToken ct);
    Task<bool> HasMembers(Guid roleId, CancellationToken ct);
}

internal interface IAccountInvitations
{
    Task Enqueue(User user, Guid? importId, OperationContext actor, CancellationToken ct, bool replacesEmail = false);
    Task EnqueueNewBatch(IReadOnlyCollection<User> users, Guid importId, OperationContext actor, CancellationToken ct);
    Task InvalidateTemporaryPassword(User user, DateTimeOffset now, CancellationToken ct);
    Task<int> CancelPending(Guid userId, CancellationToken ct);
    Task DiscardUndelivered(User user, DateTimeOffset now, CancellationToken ct);
    Task<bool> IsCoolingDown(Guid userId, DateTimeOffset now, CancellationToken ct);
}
