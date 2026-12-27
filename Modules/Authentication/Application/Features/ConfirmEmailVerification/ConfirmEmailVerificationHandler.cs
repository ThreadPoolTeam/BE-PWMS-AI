using Authentication.Domain;
using Pwms.Persistence;

namespace Authentication.Application.Features.ConfirmEmailVerification;

internal sealed class ConfirmEmailVerificationHandler(IIdentityAccounts accounts, IIdentitySessions sessions,
    IIdentityOtp codes, IIdentityPasswords passwords, IIdentityAudit audit, IUnitOfWork unit, TimeProvider clock) : IConfirmEmailVerification
{
    public async Task Execute(ConfirmEmailVerificationRequest request, OperationContext actor, CancellationToken ct)
    {
        var verified = await unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var user = await accounts.RequireActor(actor, now, token);
            if (user.EmailConfirmed || !await codes.Consume(user.Id, EmailOtp.VerifyEmail, request.Otp, token))
                return false;

            user.EmailConfirmed = true;
            if (await sessions.Revoke(user.Id, now, "EMAIL_VERIFIED_IN_OTHER_SESSION", token, actor.SessionId) > 0)
            {
                await codes.Invalidate(user.Id, now, token);
                await passwords.InvalidateResetTokens(user.Id, now, token);
            }
            user.Touch(now);
            await accounts.Save(token);
            await audit.Write(actor, "EMAIL_VERIFIED", "USER", user.Id, token,
                new { emailConfirmed = false }, new { user.EmailConfirmed });
            return true;
        }, ct);
        if (!verified) throw Errors.InvalidOtp();
    }
}
