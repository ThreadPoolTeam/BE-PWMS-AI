using BuildingBlocks.Exceptions;

namespace Authentication.Application.Features.DeactivateUser;

internal sealed class DeactivateUserHandler(UserAccountChanges changes, IIdentitySessions sessions, IIdentityPasswords passwords,
    IIdentityOtp codes, IAccountInvitations invitations, ITwoStepStore twoStep) : IDeactivateUser
{
    public Task<UserView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        changes.Execute(id, request.Version, actor, "USER_DEACTIVATED", request.Reason, async (user, _, now, token) =>
        {
            if (id == actor.UserId) throw new AppException(409, IdentityCodes.SelfDeactivation, "Bạn không thể tự ngưng tài khoản");
            user.IsActive = false;
            user.DeactivationReason = request.Reason.Trim();
            await invitations.CancelPending(user.Id, token);
            await twoStep.Forget(user.Id, now, token);
            await sessions.Revoke(user.Id, now, "USER_DEACTIVATED", token);
            await passwords.InvalidateResetTokens(user.Id, now, token);
            await codes.Invalidate(user.Id, now, token);
            return null;
        }, ct);
}
