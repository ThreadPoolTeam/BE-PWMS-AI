using Authentication.Domain;
using Pwms.Persistence;

namespace Authentication.Application.Features.VerifyPasswordResetOtp;

internal sealed class VerifyPasswordResetOtpHandler(IIdentityAccounts accounts, IIdentityOtp codes, IIdentityPasswords passwords,
    IIdentityAudit audit, IUnitOfWork unit, TimeProvider clock) : IVerifyPasswordResetOtp
{
    public async Task<ResetTokenResponse> Execute(VerifyPasswordResetOtpRequest request, OperationContext actor, CancellationToken ct)
    {
        var response = await unit.ExecuteAsync(async token =>
        {
            var email = request.Email?.Trim();
            var normalized = RequestRules.IsEmail(email) ? accounts.NormalizeEmail(email!) : string.Empty;
            var owner = await codes.FindResetUser(normalized, token);
            var user = await accounts.LockUser(owner ?? Guid.Empty, token);
            var allowed = user is { IsActive: true } && user.NormalizedEmail == normalized &&
                          !user.InvitationExpired(clock.GetUtcNow());
            if (!await codes.Consume(allowed ? user!.Id : null, EmailOtp.ResetPassword, request.Otp, token))
                return null;

            var now = clock.GetUtcNow();
            var secret = Secrets.Token();
            await passwords.InvalidateResetTokens(user!.Id, now, token);
            codes.AddResetToken(user.Id, Secrets.HashToken(secret), now.AddMinutes(10));
            await accounts.Save(token);
            await audit.Write(actor with { UserId = user.Id, Name = user.FullName }, "RESET_OTP_VERIFIED", "USER", user.Id, token);
            return new ResetTokenResponse(secret);
        }, ct);

        return response ?? throw Errors.InvalidOtp();
    }
}
