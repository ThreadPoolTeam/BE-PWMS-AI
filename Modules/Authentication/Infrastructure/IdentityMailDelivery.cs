using System.Text.Json;
using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

internal sealed class IdentityMailDelivery(IdentityDbContext db, IdentityQueries queries, IUnitOfWork unit,
    OtpCodes codes, TwoStepStore twoStep, Passwords passwords, IdentityAudit audit, InfraDbContext infra, IIdentityMailSender mail, TimeProvider clock)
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
                // An administrator can type any address, so an unverified one must not open the account.
                if (owner is not { IsActive: true, IsActivated: true, EmailConfirmed: true } || owner.NormalizedEmail != request.Email)
                    return null;

                return await PrepareOtp(owner, EmailOtp.ResetPassword, job.EventId, now, token);
            }

            if (job.EventType == EmailChangeNotice.EventType) return await PrepareEmailChanged(job, token);
            if (job.EventType == SecurityNotices.EventType) return PrepareNotice(job);
            if (job.EventType == TwoStepStore.CodeRequested) return await PrepareLoginCode(job, now, token);

            var userRequest = Read<UserMailRequest>(job.Payload);
            var user = await queries.LockUser(userRequest.UserId, token);
            if (user is not { IsActive: true }) return null;

            if (job.EventType == OtpCodes.VerificationRequested)
                return user.EmailConfirmed ? null : await PrepareOtp(user, EmailOtp.VerifyEmail, job.EventId, now, token);

            var invite = await db.Invitations.FindAsync([user.Id], token);
            if (user.IsActivated || invite is null || invite.DeliveryId != job.EventId || invite.Status != AccountInvitation.Pending)
                return null;

            // Only the link in the latest mail works, so a retry replaces the previous one.
            var secret = Secrets.Token();
            invite.ExpiresAt = now.AddHours(72);
            invite.Attempts = job.Attempts;
            await passwords.InvalidateResetTokens(user.Id, now, token);
            codes.AddResetToken(user.Id, Secrets.HashToken(secret), invite.ExpiresAt.Value);
            await db.SaveChangesAsync(token);
            await audit.Write(new OperationContext(null, null, null, null, null, userRequest.TraceId),
                "INVITATION_LINK_ISSUED", "USER", user.Id, token, after: new { invite.ExpiresAt, invite.Attempts });

            const string subject = "Tài khoản 2TY của bạn đã được tạo";
            // The fragment stays in the browser, so the secret never reaches server or proxy logs.
            var link = new UriBuilder(mail.LoginUrl) { Fragment = "activation=" + secret }.Uri.AbsoluteUri;
            return new IdentityMail(user.Email!, subject, $"""
                Xin chào {user.FullName},
                Quản trị viên đã tạo tài khoản 2TY cho bạn.
                Email đăng nhập: {user.Email}
                Mở liên kết sau để đặt mật khẩu và kích hoạt tài khoản: {link}
                Liên kết có hiệu lực trong 72 giờ và chỉ dùng được một lần.
                Cần hỗ trợ: gửi thư tới {ProjectContact.SupportEmail}
                Trân trọng,
                Đội ngũ 2TY
                """, IdentityMailTemplates.AccountCreated(subject, user.FullName, user.Email!, link), user.Id);
        }, ct);

    public async Task<bool> CanSend(OutboxMessage job, IdentityMail message, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (!await infra.Outbox.AnyAsync(m => m.EventId == job.EventId && m.Destination == job.Destination &&
                m.State == OutboxState.Leased && m.Attempts == job.Attempts && m.LeaseUntil > now, ct))
            return false;

        // This mail goes to the previous address, which no longer matches the account.
        if (job.EventType is EmailChangeNotice.EventType or SecurityNotices.EventType) return true;

        if (!await db.Users.AnyAsync(u => u.Id == message.UserId && u.IsActive && u.Email == message.Email, ct))
            return false;

        if (job.EventType == TwoStepStore.CodeRequested)
        {
            var challengeId = Read<LoginCodeMessage>(job.Payload).ChallengeId;
            return await db.LoginChallenges.AnyAsync(c => c.Id == challengeId && c.FinishedAt == null && c.ExpiresAt > now, ct);
        }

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

            if (job.EventType == SecurityNotices.EventType && state != OutboxState.Pending) payload = "{}";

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

    private async Task<IdentityMail?> PrepareEmailChanged(OutboxMessage job, CancellationToken ct)
    {
        var change = Read<EmailChangedMessage>(job.Payload);
        var fullName = await db.Users.Where(u => u.Id == change.UserId).Select(u => u.FullName).SingleOrDefaultAsync(ct);
        if (fullName is null) return null;

        const string subject = "Email đăng nhập 2TY của bạn đã bị thay đổi";
        return new IdentityMail(change.Email, subject, $"""
            Xin chào {fullName},
            Quản trị viên đã thay đổi email đăng nhập tài khoản 2TY của bạn. Địa chỉ đang nhận thư này không còn dùng để đăng nhập được nữa.
            Nếu bạn không yêu cầu thay đổi này, vui lòng báo ngay cho người quản lý của bạn hoặc gửi thư tới {ProjectContact.SupportEmail}.
            Trân trọng,
            Đội ngũ 2TY
            """, IdentityMailTemplates.EmailChanged(subject, fullName), change.UserId);
    }

    private static IdentityMail PrepareNotice(OutboxMessage job)
    {
        var notice = Read<MailNotice>(job.Payload);
        return new IdentityMail(notice.Email, notice.Subject, $"""
            Xin chào {notice.FullName},
            {notice.Intro}

            {notice.Details}

            {notice.Advice}
            Trân trọng,
            Đội ngũ 2TY
            """, IdentityMailTemplates.Notice(notice));
    }

    private async Task<IdentityMail?> PrepareLoginCode(OutboxMessage job, DateTimeOffset now, CancellationToken ct)
    {
        var request = Read<LoginCodeMessage>(job.Payload);
        var user = await queries.LockUser(request.UserId, ct);
        var challenge = await db.LoginChallenges.AsNoTracking().SingleOrDefaultAsync(c => c.Id == request.ChallengeId, ct);
        if (user is not { IsActive: true } || challenge is null || twoStep.ReadCode(challenge, now) is not { } code) return null;

        var shown = MailCode.Show(code);
        var minutes = Math.Max(1, (int)(challenge.CodeExpiresAt!.Value - now).TotalMinutes);
        const string subject = "Mã đăng nhập 2TY";
        return new IdentityMail(user.Email!, subject, $"""
            Xin chào {user.FullName},
            Mã đăng nhập của bạn: {shown}
            Mã có hiệu lực {minutes} phút. Vui lòng không chia sẻ mã này với bất kỳ ai.
            Nếu không phải bạn đang đăng nhập, có người đã biết mật khẩu của bạn. Hãy đổi mật khẩu ngay.
            Trân trọng,
            Đội ngũ 2TY
            """, IdentityMailTemplates.LoginCode(subject, user.FullName, shown, minutes), user.Id);
    }

    private async Task<IdentityMail?> PrepareOtp(User user, string purpose, Guid deliveryId, DateTimeOffset now, CancellationToken ct)
    {
        var issued = await codes.Issue(user, purpose, deliveryId, now, ct);
        if (issued is not var (code, expiresAt)) return null;
        var minutes = Math.Max(1, (int)(expiresAt - now).TotalMinutes);
        var reset = purpose == EmailOtp.ResetPassword;
        var otp = reset ? MailCode.Show(code) : code;
        var subject = reset ? "Mã đặt lại mật khẩu 2TY" : "Mã xác thực email 2TY";
        var html = reset ? IdentityMailTemplates.ResetPassword(subject, user.FullName, otp, minutes)
            : IdentityMailTemplates.VerifyEmail(subject, user.FullName, otp, minutes);
        return new IdentityMail(user.Email!, subject, $"""
            Xin chào {user.FullName},
            Mã xác thực của bạn: {otp}
            Mã có hiệu lực {minutes} phút. Vui lòng không chia sẻ mã này với bất kỳ ai.
            Cần hỗ trợ: gửi thư tới {ProjectContact.SupportEmail}
            Trân trọng,
            Đội ngũ 2TY
            """, html, user.Id);
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("Mail request is empty.");
}
