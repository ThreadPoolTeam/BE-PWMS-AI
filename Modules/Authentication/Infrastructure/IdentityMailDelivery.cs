using System.Text.Json;
using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

internal sealed class IdentityMailDelivery(IdentityDbContext db, IdentityQueries queries, IUnitOfWork unit,
    OtpCodes codes, Passwords passwords, IdentityAudit audit, InfraDbContext infra, IIdentityMailSender mail, TimeProvider clock)
{
    public Task<IdentityMail?> Prepare(OutboxMessage job, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            if (job.EventType == ForgotPasswordHandler.EventType)
            {
                var request = Read<ResetRequestMessage>(job.Payload);
                var id = await db.Users.AsNoTracking().Where(u => u.NormalizedEmail == request.Email && u.IsActive)
                    .Select(u => (Guid?)u.Id).SingleOrDefaultAsync(token);
                if (id is null) return null;
                var owner = await queries.LockUser(id.Value, token);
                if (owner is not { IsActive: true } || owner.NormalizedEmail != request.Email ||
                    OtpCodes.InvitationExpired(owner, now))
                    return null;

                return await PrepareOtp(owner, OtpCodes.ResetPassword, now, token);
            }

            var userRequest = Read<UserMailRequest>(job.Payload);
            var user = await queries.LockUser(userRequest.UserId, token);
            if (user is null) return null;

            if (job.EventType == OtpCodes.VerificationRequested)
                return !user.IsActive || (user.EmailConfirmed && (!user.MustChangePassword || user.TemporaryPasswordExpiresAt is null))
                    ? null : await PrepareOtp(user, OtpCodes.VerifyEmail, now, token);

            var invite = await db.Invitations.FindAsync([user.Id], token);
            if (invite is null || invite.DeliveryId != job.EventId || invite.Status != AccountInvitation.Pending ||
                user.ActivatedAt is not null) return null;

            var temporaryPassword = passwords.IssueTemporary(user, now);
            invite.ExpiresAt = user.TemporaryPasswordExpiresAt;
            invite.Attempts = job.Attempts;
            user.Touch(now);
            await db.SaveChangesAsync(token);
            await audit.Write(new OperationContext(null, null, null, null, null, userRequest.TraceId),
                "INVITATION_PASSWORD_ISSUED", "USER", user.Id, token, after: new { invite.ExpiresAt, invite.Attempts });

            return new IdentityMail(user.Email!, "Thư mời sử dụng PWMS", $"""
                Xin chào {user.FullName},
                Địa chỉ đăng nhập: {mail.LoginUrl}
                Tên đăng nhập: {user.UserName}
                Mật khẩu tạm: {temporaryPassword}
                Mật khẩu tạm có hiệu lực 72 giờ. Hãy xác thực email và đổi mật khẩu sau khi đăng nhập.
                """);
        }, ct);

    public Task Finish(OutboxMessage job, OutboxState state, bool sent, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var payload = job.Payload;
            if (job.EventType == ForgotPasswordHandler.EventType && state != OutboxState.Pending)
            {
                var resetRequest = Read<ResetRequestMessage>(payload);
                payload = JsonSerializer.Serialize(new { resetRequest.EmailKey, resetRequest.Ip, resetRequest.TraceId }, JsonSerializerOptions.Web);
            }

            var delay = TimeSpan.FromMinutes(Math.Max(1, job.Attempts));
            var updated = await infra.Outbox.Where(m => m.EventId == job.EventId && m.Destination == job.Destination &&
                    m.State == OutboxState.Leased && m.Attempts == job.Attempts)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.State, state)
                    .SetProperty(m => m.LeaseUntil, (DateTimeOffset?)null)
                    .SetProperty(m => m.Payload, payload)
                    .SetProperty(m => m.NextAttemptAt, now.Add(delay)), token);
            if (updated == 0 || job.EventType != Invitations.EventType || state == OutboxState.Pending)
                return updated;

            var request = Read<UserMailRequest>(payload);
            await queries.LockUser(request.UserId, token);
            var invitationStatus = sent ? AccountInvitation.Sent : AccountInvitation.Failed;
            var invitationUpdated = await db.Invitations.Where(i => i.UserId == request.UserId &&
                    i.DeliveryId == job.EventId && i.Status == AccountInvitation.Pending)
                .ExecuteUpdateAsync(p => p.SetProperty(i => i.Status, invitationStatus)
                    .SetProperty(i => i.SentAt, sent ? now : (DateTimeOffset?)null)
                    .SetProperty(i => i.Attempts, job.Attempts), token);
            if (invitationUpdated > 0)
                await audit.Write(new OperationContext(null, null, null, null, null, request.TraceId),
                    "INVITATION_DELIVERY", "USER", request.UserId, token, new { Status = AccountInvitation.Pending },
                    new { Status = invitationStatus, job.Attempts }, succeeded: sent);
            return updated;
        }, ct);

    private async Task<IdentityMail?> PrepareOtp(User user, string purpose, DateTimeOffset now, CancellationToken ct)
    {
        var otp = await codes.Issue(user, purpose, now, ct);
        if (otp is null) return null;
        var subject = purpose == OtpCodes.ResetPassword ? "Mã đặt lại mật khẩu PWMS" : "Mã xác thực email PWMS";
        return new IdentityMail(user.Email!, subject, $"Mã xác thực: {otp}{Environment.NewLine}Mã có hiệu lực 10 phút.");
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("Mail request is empty.");
}
