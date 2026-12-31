using Authentication.Domain;

namespace Authentication.Application;

internal static class SecurityPolicyText
{
    private static readonly (string Name, Func<SecurityPolicy, object> Value)[] Fields =
    [
        ("Độ dài mật khẩu tối thiểu", p => p.PasswordMinLength),
        ("Số mật khẩu cũ không được dùng lại", p => p.PasswordHistoryCount),
        ("Số lần đăng nhập sai trước khi khóa", p => p.FailedLoginLimit),
        ("Thời gian đếm số lần sai (phút)", p => p.FailedLoginWindowMinutes),
        ("Thời gian khóa tài khoản (phút)", p => p.LockoutMinutes),
        ("Hạn phiên khi không dùng (phút)", p => p.SessionIdleMinutes),
        ("Hạn phiên tối đa (giờ)", p => p.SessionMaxHours),
        ("Số lần sai mỗi IP trong 1 giờ", p => p.IpFailedLoginLimit),
        ("Số lần sai mỗi IP khi bỏ qua Turnstile", p => p.IpFailedLoginLimitWithoutTurnstile),
        ("Thời gian chặn IP (phút)", p => p.IpBlockMinutes),
        ("Bỏ qua Turnstile", p => p.SkipTurnstile ? "Bật" : "Tắt"),
        ("Số tài khoản bị khóa để cảnh báo", p => p.LockedAccountsAlertCount),
        ("Thời gian đếm tài khoản bị khóa (phút)", p => p.LockedAccountsAlertWindowMinutes),
        ("Số mã đặt lại trong ngày để cảnh báo", p => p.ResetCodesAlertCount),
        ("Thời gian gộp cảnh báo (phút)", p => p.AlertGroupingMinutes)
    ];

    public static string Changes(SecurityPolicy before, SecurityPolicy after) =>
        string.Join('\n', Fields.Where(f => !f.Value(before).Equals(f.Value(after)))
            .Select(f => $"{f.Name}: {f.Value(before)} thành {f.Value(after)}."));
}
