namespace Authentication.Application.Features.UnlockUser;

internal sealed class UnlockUserHandler(UserAccountChanges changes) : IUnlockUser
{
    public Task<UserView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        changes.Execute(id, request.Version, actor, "USER_UNLOCKED", request.Reason, (user, _, _, _) =>
        {
            user.ClearLockout();
            return Task.FromResult<object?>(null);
        }, ct);
}
