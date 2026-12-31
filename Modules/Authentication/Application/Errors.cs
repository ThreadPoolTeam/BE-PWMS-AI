using BuildingBlocks.Exceptions;

namespace Authentication.Application;

internal static class Errors
{
    public static AppException InvalidCredentials() =>
        new(401, IdentityCodes.InvalidCredentials, "Email hoặc mật khẩu không đúng");

    public static AppException AccountLocked(TimeSpan remaining) => new(423, IdentityCodes.AccountLocked,
        $"Tài khoản tạm khóa do nhập sai nhiều lần. Vui lòng thử lại sau {Minutes(remaining)} phút") { RetryAfterSeconds = Seconds(remaining) };

    public static AppException AccountDeactivated() =>
        new(401, IdentityCodes.AccountDeactivated, "Tài khoản đã ngưng hoạt động. Vui lòng liên hệ quản trị viên");

    public static AppException TooManyFailures(TimeSpan remaining) => new(429, IdentityCodes.TooManyFailures,
        $"Có quá nhiều lần đăng nhập sai từ mạng này. Vui lòng thử lại sau {Minutes(remaining)} phút") { RetryAfterSeconds = Seconds(remaining) };

    public static AppException TooManyWrongCodes(TimeSpan remaining) => new(429, IdentityCodes.TooManyFailures,
        $"Nhập sai mã quá nhiều lần. Vui lòng thử lại sau {Minutes(remaining)} phút") { RetryAfterSeconds = Seconds(remaining) };

    public static AppException TurnstileFailed() =>
        new(422, IdentityCodes.TurnstileFailed, "Chưa xác minh được bạn không phải robot. Vui lòng thử lại");

    public static AppException InvalidLoginStep() =>
        new(401, IdentityCodes.InvalidLoginStep, "Bước xác thực đã hết hạn. Vui lòng đăng nhập lại");

    public static AppException CodeCooldown(int seconds) =>
        new(429, ApiCodes.TooManyRequests, "Vui lòng chờ trước khi gửi lại mã") { RetryAfterSeconds = seconds };

    private static int Seconds(TimeSpan remaining) => Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
    private static int Minutes(TimeSpan remaining) => Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));

    public static AppException InvalidRefresh() =>
        new(401, IdentityCodes.InvalidRefresh, "Phiên đăng nhập đã hết hiệu lực");

    public static AppException InvalidOtp() =>
        new(422, IdentityCodes.OtpInvalid, "Mã xác thực không đúng hoặc đã hết hạn");

    public static AppException InvalidReset() =>
        new(422, IdentityCodes.InvalidReset, "Mã đặt lại mật khẩu không hợp lệ hoặc đã hết hạn");

    public static AppException EmailChangeReason() =>
        new(422, ApiCodes.ValidationFailed, "Dữ liệu chưa hợp lệ",
            new Dictionary<string, string[]> { ["reason"] = ["Cần nhập lý do khi đổi email"] });

    public static AppException NotFound() =>
        new(404, ApiCodes.NotFound, "Không tìm thấy dữ liệu");

    public static AppException StaleVersion() =>
        new(409, ApiCodes.VersionConflict, "Dữ liệu đã thay đổi, vui lòng tải lại");

    public static AppException Forbidden() =>
        new(403, ApiCodes.Forbidden, "Bạn không có quyền thực hiện thao tác này");

    public static AppException LastAdmin() =>
        new(409, IdentityCodes.LastAdmin, "Hệ thống phải còn ít nhất một quản trị viên hệ thống đang hoạt động");

    /// <summary>The password was correct. The browser holds the token of this login in a cookie, so it is not repeated here.</summary>
    internal sealed class MfaRequired(PendingLogin pending) : AppException(403, IdentityCodes.MfaRequired, "Cần xác thực bước 2 để đăng nhập")
    {
        public override IReadOnlyDictionary<string, object?> Details { get; } =
            new Dictionary<string, object?> { ["method"] = pending.Method, ["expiresAt"] = pending.ExpiresAt };
    }
}
