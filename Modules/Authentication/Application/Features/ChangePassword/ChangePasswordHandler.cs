using BuildingBlocks.Exceptions;
using Microsoft.AspNetCore.Identity;
using Pwms.Persistence;

namespace Authentication.Application.Features.ChangePassword;

internal sealed class ChangePasswordHandler(IIdentityAccounts accounts, IUnitOfWork unit, IIdentityAudit audit,
    IIdentitySessions sessions, IIdentityPasswords passwords, IIdentityOtp codes, ITwoStepStore twoStep, PasswordNotice notice, TimeProvider clock) : IChangePassword
{
    public async Task Execute(ChangePasswordRequest request, OperationContext actor, CancellationToken ct)
    {
        var changed = await unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var user = await accounts.RequireActor(actor, now, token);
            var policy = await accounts.Policy(token);
            var current = await sessions.Find(actor.SessionId!.Value, user.Id, token) ?? throw Errors.Forbidden();
            if (!user.EmailConfirmed)
                throw new AppException(403, IdentityCodes.EmailVerificationRequired, "Cần xác thực email");
            if (passwords.Verify(user, user.PasswordHash!, request.CurrentPassword) == PasswordVerificationResult.Failed)
            {
                current.FailedPasswordChangeTimes = [.. current.FailedPasswordChangeTimes.Where(t => t > now.AddMinutes(-15)), now];
                if (current.FailedPasswordChangeTimes.Length >= 5)
                {
                    current.Revoke(now, "PASSWORD_CHANGE_FAILURE_LIMIT");
                    await codes.Invalidate(user.Id, now, token);
                    await passwords.InvalidateResetTokens(user.Id, now, token);
                    await audit.Write(actor, "SESSION_REVOKED", "SESSION", current.Id, token,
                        after: new { current.RevokedAt }, reason: "PASSWORD_CHANGE_FAILURE_LIMIT");
                }

                await accounts.Save(token);
                await audit.Write(actor, "PASSWORD_CHANGED", "USER", user.Id, token,
                    succeeded: false, reason: IdentityCodes.InvalidCurrentPassword);
                return false;
            }

            current.FailedPasswordChangeTimes = [];
            await passwords.Change(user, request.NewPassword, request.ConfirmPassword, policy, now, token);
            user.Touch(now);
            await sessions.Revoke(user.Id, now, "PASSWORD_CHANGED", token, actor.SessionId);
            await twoStep.Forget(user.Id, now, token);
            await accounts.Save(token);
            await audit.Write(actor, "PASSWORD_CHANGED", "USER", user.Id, token);
            await notice.Send(user, "thay đổi", actor, now, token);
            return true;
        }, ct);
        if (!changed) throw new AppException(422, IdentityCodes.InvalidCurrentPassword, "Mật khẩu hiện tại không đúng",
            new Dictionary<string, string[]> { ["currentPassword"] = ["Mật khẩu hiện tại không đúng"] });
    }
}
