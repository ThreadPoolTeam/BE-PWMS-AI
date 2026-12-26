using Pwms.Persistence;

namespace Authentication.Application.Features.ResetPassword;

internal sealed class ResetPasswordHandler(IIdentityAccounts accounts, IIdentityOtp codes, IUnitOfWork unit,
    IIdentityPasswords passwords, IIdentitySessions sessions, IIdentityAudit audit,
    IAccountInvitations invitations, TimeProvider clock) : IResetPassword
{
    public async Task Execute(ResetPasswordRequest request, OperationContext actor, CancellationToken ct)
    {
        var resetToken = request.ResetToken?.Trim();
        if (!Secrets.IsToken(resetToken)) throw Errors.InvalidReset();
        var hash = Secrets.HashToken(resetToken!);
        await unit.ExecuteAsync(async token =>
        {
            var owner = await codes.FindResetOwner(hash, token) ?? throw Errors.InvalidReset();
            var user = await accounts.LockUser(owner, token);
            var now = clock.GetUtcNow();
            if (user is not { IsActive: true } || user.InvitationExpired(now) || !await codes.IsResetTokenActive(hash, now, token))
                throw Errors.InvalidReset();

            var previous = new { user.MustChangePassword, user.LockoutEnd };
            await passwords.Change(user, request.NewPassword, request.ConfirmPassword, await accounts.Policy(token), now, token);
            await invitations.CancelPending(user.Id, token);
            user.EmailConfirmed = true;
            user.ActivatedAt ??= now;
            user.Touch(now);
            await sessions.Revoke(user.Id, now, "PASSWORD_RESET", token);
            await accounts.Save(token);
            await audit.Write(actor with { UserId = user.Id, Name = user.FullName }, "PASSWORD_RESET", "USER",
                user.Id, token, previous, new { user.MustChangePassword, user.LockoutEnd });
            return true;
        }, ct);
    }
}
