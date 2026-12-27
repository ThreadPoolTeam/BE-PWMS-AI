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
            var lease = await infra.Database.SqlQuery<int>($"""
                SELECT 1 AS "Value" FROM infra.outbox
                WHERE event_id = {job.EventId} AND destination = 'MAIL' AND state = 'LEASED'
                  AND attempts = {job.Attempts} AND lease_until > {now}
                FOR UPDATE
                """).ToArrayAsync(token);
            if (lease.Length == 0) return null;

            if (job.EventType == PasswordResetQueue.EventType)
            {
                var request = Read<ResetRequestMessage>(job.Payload);
                var id = await db.Users.AsNoTracking().Where(u => u.NormalizedEmail == request.Email && u.IsActive)
                    .Select(u => (Guid?)u.Id).SingleOrDefaultAsync(token);
                if (id is null) return null;
                var owner = await queries.LockUser(id.Value, token);
                if (owner is not { IsActive: true } || owner.NormalizedEmail != request.Email ||
                    owner.InvitationExpired(now))
                    return null;

                return await PrepareOtp(owner, EmailOtp.ResetPassword, job.EventId, now, token);
            }

            var userRequest = Read<UserMailRequest>(job.Payload);
            var user = await queries.LockUser(userRequest.UserId, token);
            if (user is not { IsActive: true }) return null;

            if (job.EventType == OtpCodes.VerificationRequested)
                return user.EmailConfirmed && (!user.MustChangePassword || user.TemporaryPasswordExpiresAt is null)
                    ? null : await PrepareOtp(user, EmailOtp.VerifyEmail, job.EventId, now, token);

            var invite = await db.Invitations.FindAsync([user.Id], token);
            if (!user.MustChangePassword || invite is null || invite.DeliveryId != job.EventId || invite.Status != AccountInvitation.Pending ||
                (user.ActivatedAt is not null && (!invite.ReplacesEmail ||
                    await db.Sessions.AnyAsync(s => s.UserId == user.Id && s.CreatedAt >= invite.QueuedAt, token)))) return null;

            var temporaryPassword = passwords.IssueTemporary(user, now);
            invite.ExpiresAt = user.TemporaryPasswordExpiresAt;
            invite.Attempts = job.Attempts;
            user.Touch(now);
            await db.SaveChangesAsync(token);
            await audit.Write(new OperationContext(null, null, null, null, null, userRequest.TraceId),
                "INVITATION_PASSWORD_ISSUED", "USER", user.Id, token, after: new { invite.ExpiresAt, invite.Attempts });

            const string subject = "Thông tin đăng nhập và xác thực tài khoản PWMS";
            return new IdentityMail(user.Email!, subject, $"""
                Xin chào {user.FullName},
                Địa chỉ đăng nhập: {mail.LoginUrl}
                Tên đăng nhập: {user.UserName}
                Mật khẩu tạm: {temporaryPassword}
                Mật khẩu tạm có hiệu lực 72 giờ. Hãy xác thực email và đổi mật khẩu sau khi đăng nhập.
                """, IdentityMailTemplates.AccountCredentials(subject, user.FullName, user.UserName!, temporaryPassword, mail.LoginUrl), user.Id);
        }, ct);

    public async Task<bool> CanSend(OutboxMessage job, IdentityMail message, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (!await infra.Outbox.AnyAsync(m => m.EventId == job.EventId && m.Destination == job.Destination &&
                m.State == OutboxState.Leased && m.Attempts == job.Attempts && m.LeaseUntil > now, ct))
            return false;

        if (!await db.Users.AnyAsync(u => u.Id == message.UserId && u.IsActive && u.Email == message.Email, ct))
            return false;

        return job.EventType == Invitations.EventType
            ? await db.Invitations.AnyAsync(i => i.UserId == message.UserId && i.DeliveryId == job.EventId &&
                i.Status == AccountInvitation.Pending, ct)
            : await db.Otps.AnyAsync(x => x.UserId == message.UserId && x.DeliveryId == job.EventId &&
                x.InvalidatedAt == null && x.ExpiresAt > now, ct);
    }

    public Task Finish(OutboxMessage job, OutboxState state, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var payload = job.Payload;
            if (job.EventType == PasswordResetQueue.EventType && state != OutboxState.Pending)
            {
                var resetRequest = Read<ResetRequestMessage>(payload);
                payload = JsonSerializer.Serialize(new { resetRequest.EmailKey, resetRequest.Ip, resetRequest.TraceId },
                    JsonSerializerOptions.Web);
            }

            var delay = TimeSpan.FromMinutes(Math.Max(1, job.Attempts));
            var updated = await infra.Outbox.Where(m => m.EventId == job.EventId && m.Destination == job.Destination &&
                    m.State == OutboxState.Leased && m.Attempts == job.Attempts && m.LeaseUntil > now)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.State, state)
                    .SetProperty(m => m.LeaseUntil, (DateTimeOffset?)null)
                    .SetProperty(m => m.Payload, payload)
                    .SetProperty(m => m.NextAttemptAt, now.Add(delay)), token);
            if (updated == 0 || job.EventType != Invitations.EventType || state == OutboxState.Pending)
                return updated;

            var request = Read<UserMailRequest>(payload);
            await queries.LockUser(request.UserId, token);
            var sent = state == OutboxState.Sent;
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

    private async Task<IdentityMail?> PrepareOtp(User user, string purpose, Guid deliveryId, DateTimeOffset now, CancellationToken ct)
    {
        var issued = await codes.Issue(user, purpose, deliveryId, now, ct);
        if (issued is not var (otp, expiresAt)) return null;
        var minutes = Math.Max(1, (int)(expiresAt - now).TotalMinutes);
        var reset = purpose == EmailOtp.ResetPassword;
        var subject = reset ? "Mã đặt lại mật khẩu PWMS" : "Mã xác thực email PWMS";
        var html = reset ? IdentityMailTemplates.ResetPassword(subject, user.FullName, otp, minutes)
            : IdentityMailTemplates.VerifyEmail(subject, user.FullName, otp, minutes);
        return new IdentityMail(user.Email!, subject, $"Mã xác thực: {otp}{Environment.NewLine}Mã có hiệu lực {minutes} phút.", html, user.Id);
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("Mail request is empty.");
}
