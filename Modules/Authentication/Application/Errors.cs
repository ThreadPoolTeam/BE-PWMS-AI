using BuildingBlocks.Exceptions;

namespace Authentication.Application;

internal static class Errors
{
    public static AppException InvalidCredentials() =>
        new(401, IdentityCodes.InvalidCredentials, "Email hoặc mật khẩu không đúng");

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
        new(409, IdentityCodes.LastAdmin, "Hệ thống phải còn người dùng hoạt động có quyền quản lý tài khoản và vai trò");
}
