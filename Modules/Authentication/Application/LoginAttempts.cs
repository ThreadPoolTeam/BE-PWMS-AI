using Authentication.Domain;
using BuildingBlocks.Exceptions;

namespace Authentication.Application;

/// <summary>Counts wrong passwords and wrong second-step codes, per account and per address.</summary>
internal sealed class LoginAttempts(ILoginFailures failures, IIdentityAccounts accounts, IHumanCheck human,
    ISecurityAlerts alerts, ISecurityNotices notices, IIdentityAudit audit, TimeProvider clock)
{
    public async Task RequireOpenAddress(string? ip, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (await failures.BlockedUntil(LoginFailure.Address, ClientAddress.Group(ip), now, ct) is { } until)
            throw Errors.TooManyFailures(until - now);
    }

    public async Task<DateTimeOffset?> LockedUntil(User? user, string email, DateTimeOffset now, CancellationToken ct) =>
        user is null ? await failures.BlockedUntil(LoginFailure.UnknownEmail, email, now, ct)
            : user.IsLocked(now) ? user.LockoutEnd : null;

    /// <summary>Records one failure and returns when the lock ends if this failure caused one.</summary>
    public async Task<DateTimeOffset?> Fail(User? user, string email, SecurityPolicy policy, OperationContext subject,
        DateTimeOffset now, CancellationToken ct)
    {
        DateTimeOffset? lockedUntil = null;
        if (user is null)
        {
            // An address without an account locks the same way. Otherwise a lock would reveal which addresses exist.
            var unknown = await failures.Lock(LoginFailure.UnknownEmail, email, now, ct);
            if (unknown.Record(now, TimeSpan.FromMinutes(policy.FailedLoginWindowMinutes), policy.FailedLoginLimit,
                    TimeSpan.FromMinutes(policy.LockoutMinutes)))
                lockedUntil = unknown.BlockedUntil;
            await accounts.Save(ct);
        }
        else
        {
            var before = new { user.AccessFailedCount, user.LockoutEnd };
            if (user.RecordFailedLogin(now, policy)) lockedUntil = user.LockoutEnd;
            await accounts.Save(ct);
            if (lockedUntil is not null) await ReportLock(user, before, policy, subject, now, ct);
        }

        await CountAddress(policy, subject.Ip, now, ct);
        return lockedUntil;
    }

    public async Task CountAddress(SecurityPolicy policy, string? ip, DateTimeOffset now, CancellationToken ct)
    {
        var address = ClientAddress.Group(ip);
        var record = await failures.Lock(LoginFailure.Address, address, now, ct);
        // Requests that were already running when the block started must not extend it or report it again.
        if (record.BlockedUntil > now) return;
        var limit = human.IsSkipped(policy) ? policy.IpFailedLoginLimitWithoutTurnstile : policy.IpFailedLoginLimit;
        var blocked = record.Record(now, TimeSpan.FromHours(1), limit, TimeSpan.FromMinutes(policy.IpBlockMinutes));
        await accounts.Save(ct);
        if (blocked)
            await alerts.Raise(SecurityAlert.AddressBlocked,
                $"Địa chỉ IP {address} bị chặn {policy.IpBlockMinutes} phút vì có {limit} lần đăng nhập sai trong 1 giờ.", policy, ct);
    }

    private async Task ReportLock(User user, object before, SecurityPolicy policy, OperationContext subject,
        DateTimeOffset now, CancellationToken ct)
    {
        await audit.Write(subject, "ACCOUNT_LOCKED", "USER", user.Id, ct, before, new { user.AccessFailedCount, user.LockoutEnd });

        if (user is { IsActive: true, IsActivated: true, EmailConfirmed: true } && !(user.LockoutNoticeAt > now.AddDays(-1)))
        {
            user.LockoutNoticeAt = now;
            await accounts.Save(ct);
            await notices.Send([new MailNotice(user.Email!, user.FullName, "Tài khoản 2TY của bạn đang bị tạm khóa",
                $"Có người đã nhập sai thông tin đăng nhập nhiều lần nên tài khoản bị khóa đến {NoticeText.Time(user.LockoutEnd!.Value)}.",
                NoticeText.Source(subject, now),
                "Nếu là bạn, vui lòng chờ hết thời gian khóa rồi đăng nhập lại. Nếu không phải bạn, tài khoản vẫn an toàn khi mật khẩu chưa bị lộ. Hãy đổi mật khẩu nếu bạn nghi ngờ có người biết.")], ct);
        }

        var locked = await failures.AccountsLockedSince(now.AddMinutes(-policy.LockedAccountsAlertWindowMinutes), ct);
        if (locked >= policy.LockedAccountsAlertCount)
            await alerts.Raise(SecurityAlert.AccountsLocked,
                $"{locked} tài khoản bị khóa trong {policy.LockedAccountsAlertWindowMinutes} phút. Gần nhất là {NoticeText.Account(user)}, từ địa chỉ IP {subject.Ip ?? "không rõ"}.",
                policy, ct);
    }
}
