namespace Authentication.Application.Features.AdminResetPassword;

internal sealed class AdminResetPasswordHandler(UserAccountChanges changes, IIdentityPasswords passwords,
    IIdentityOtp codes, IAccountInvitations invitations, IIdentitySessions sessions) : IAdminResetPassword
{
    public async Task<TemporaryPasswordResponse> Execute(Guid id, ReasonedChange request,
        OperationContext actor, CancellationToken ct)
    {
        string? password = null;
        var view = await changes.Execute(id, request.Version, actor, "ADMIN_PASSWORD_RESET", request.Reason,
            async (user, _, now, token) =>
            {
                password = passwords.IssueTemporary(user, now);
                await passwords.InvalidateResetTokens(user.Id, now, token);
                await codes.Invalidate(user.Id, now, token);
                await invitations.CancelPending(user.Id, token);
                await sessions.Revoke(user.Id, now, "ADMIN_PASSWORD_RESET", token);
                return null;
            }, ct);
        return new TemporaryPasswordResponse(view, password!);
    }
}
