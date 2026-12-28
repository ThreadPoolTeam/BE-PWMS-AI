namespace Authentication.Application.Features.ActivateUser;

internal sealed class ActivateUserHandler(UserAccountChanges changes, IAccountInvitations invitations) : IActivateUser
{
    public Task<UserView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        changes.Execute(id, request.Version, actor, "USER_ACTIVATED", request.Reason, async (user, _, _, token) =>
        {
            var needsInvitation = user is { IsActive: false, IsActivated: false };
            user.IsActive = true;
            user.DeactivationReason = null;
            if (needsInvitation) await invitations.Enqueue(user, null, actor, token);
            return null;
        }, ct);
}
