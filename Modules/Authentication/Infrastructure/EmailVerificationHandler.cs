using Authentication.Application;
using Authentication.Application.Features.ConfirmEmailVerification;
using Authentication.Application.Features.SendEmailVerification;
using Authentication.Application.Features.VerifyPasswordResetOtp;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

internal sealed class EmailVerificationHandler(IdentityDbContext db, IdentityQueries queries,
    IUnitOfWork unit, OtpCodes codes, Passwords passwords, Sessions sessions, IdentityAudit audit, TimeProvider clock)
    : ISendEmailVerification, IConfirmEmailVerification, IVerifyPasswordResetOtp
{
    public async Task Execute(OperationContext actor, CancellationToken ct)
    {
        var retryAfter = await unit.ExecuteAsync(async token =>
        {
            var user = await queries.RequireActor(actor, clock.GetUtcNow(), token);
            var session = await db.Sessions.SingleAsync(s => s.Id == actor.SessionId, token);
            return session.IsEmailVerified(user) ? null : await codes.QueueVerification(user.Id, actor, token);
        }, ct);
        if (retryAfter is { } seconds)
            throw new BuildingBlocks.Exceptions.AppException(429, ApiCodes.TooManyRequests, "Vui lòng chờ trước khi gửi lại mã")
            {
                RetryAfterSeconds = seconds
            };
    }

    public async Task Execute(ConfirmEmailVerificationRequest request, OperationContext actor, CancellationToken ct)
    {
        var verified = await unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var user = await queries.RequireActor(actor, now, token);
            var session = await db.Sessions.SingleAsync(s => s.Id == actor.SessionId, token);
            if (session.IsEmailVerified(user) || !await codes.Consume(user.Id, OtpCodes.VerifyEmail, request.Otp, token))
                return false;
            var verifiedBefore = user.EmailConfirmed;
            user.EmailConfirmed = true;
            session.ConfirmEmail(now);
            await sessions.Revoke(user.Id, now, "EMAIL_VERIFIED_IN_OTHER_SESSION", token, session.Id);
            user.Touch(now);
            await db.SaveChangesAsync(token);
            await audit.Write(actor, "EMAIL_VERIFIED", "USER", user.Id, token,
                new { emailConfirmed = verifiedBefore }, new { user.EmailConfirmed });
            return true;
        }, ct);
        if (!verified) throw OtpCodes.Invalid();
    }

    public async Task<ResetTokenResponse> Execute(VerifyPasswordResetOtpRequest request, OperationContext actor, CancellationToken ct)
    {
        var response = await unit.ExecuteAsync(async token =>
        {
            var normalized = request.Email is { Length: <= 254 } && !request.Email.Any(char.IsControl)
                ? queries.NormalizeEmail(request.Email) : string.Empty;
            var owner = await db.Users.AsNoTracking().Where(u => u.NormalizedEmail == normalized && u.IsActive)
                .Select(u => (Guid?)u.Id).SingleOrDefaultAsync(token);
            var user = await queries.LockUser(owner ?? Guid.Empty, token);
            var allowed = user is { IsActive: true } && user.NormalizedEmail == normalized && !OtpCodes.InvitationExpired(user, clock.GetUtcNow());
            var consumed = await codes.Consume(allowed ? user!.Id : null, OtpCodes.ResetPassword, request.Otp, token);
            if (!consumed) return null;

            var now = clock.GetUtcNow();
            var secret = Secrets.Token();
            await passwords.InvalidateResetTokens(user!.Id, now, token);
            db.ResetTokens.Add(new PasswordResetToken { UserId = user.Id, Hash = Secrets.HashToken(secret),
                ExpiresAt = now.AddMinutes(10) });
            await db.SaveChangesAsync(token);
            await audit.Write(actor with { UserId = user.Id, Name = user.FullName }, "RESET_OTP_VERIFIED",
                "USER", user.Id, token);
            return new ResetTokenResponse(secret);
        }, ct);

        return response ?? throw OtpCodes.Invalid();
    }
}
