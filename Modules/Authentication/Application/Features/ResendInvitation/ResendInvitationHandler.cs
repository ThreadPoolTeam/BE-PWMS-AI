using BuildingBlocks.Exceptions;

namespace Authentication.Application.Features.ResendInvitation;

internal sealed class ResendInvitationHandler(UserAccountChanges changes, IIdentityOtp codes,
    IIdentityPasswords passwords, IAccountInvitations invitations) : IResendInvitation
{
    public async Task Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        await changes.Execute(id, request.Version, actor, "INVITATION_RESENT", request.Reason, async (user, _, now, token) =>
        {
            if (!user.IsActive || user.IsActivated)
                throw new AppException(409, IdentityCodes.InvitationUnavailable, "Không thể gửi lại thư tạo tài khoản cho người dùng này");
            if (await invitations.IsCoolingDown(user.Id, now, token))
                throw new AppException(429, ApiCodes.TooManyRequests, "Vui lòng chờ 60 giây trước khi gửi lại thư tạo tài khoản");
            await codes.Invalidate(user.Id, now, token);
            await passwords.InvalidateResetTokens(user.Id, now, token);
            await invitations.Enqueue(user, null, actor, token);
            return null;
        }, ct);
}
