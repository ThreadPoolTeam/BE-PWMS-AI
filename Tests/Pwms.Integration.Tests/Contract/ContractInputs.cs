using System.Text.Json.Nodes;

namespace Pwms.Integration.Tests.Contract;

internal sealed partial class ContractEnvironment
{
    public JsonObject Json(ContractRoute route) => (route.Method, route.Path) switch
    {
        (_, "/auth/login") => Parse(new { email = "contractstaff@example.test", password = ContractAssert.Password }),
        (_, "/auth/forgot-password") => Parse(new { email = "contractstaff@example.test" }),
        (_, "/auth/forgot-password/verify-otp") => Parse(new { email = "contractstaff@example.test", otp = ContractAssert.MailCode }),
        (_, "/auth/login/verify") => Parse(new { code = ContractAssert.MailCode, rememberDevice = false }),
        (_, "/auth/login/authenticator") => Parse(new { code = ContractAssert.MailCode }),
        (_, "/auth/login/authenticator/confirm" or "/auth/two-step/recovery-codes") => Parse(new { code = ContractAssert.Otp }),
        (_, "/auth/reset-password") => Parse(new { resetToken = ContractAssert.InvalidToken,
            newPassword = ContractAssert.NewPassword, confirmPassword = ContractAssert.NewPassword }),
        (_, "/auth/email-verification/confirm") => Parse(new { otp = ContractAssert.Otp }),
        (_, "/profile") => Parse(new { version = 1, phoneNumber = "0900000001" }),
        (_, "/profile/password") => Parse(new { currentPassword = ContractAssert.Password,
            newPassword = ContractAssert.NewPassword, confirmPassword = ContractAssert.NewPassword }),
        ("POST", "/users") => Parse(new { email = "created@example.test",
            employeeCode = "0001", fullName = "Nguyễn Văn An", phoneNumber = "0900000002", department = "Kho",
            roleIds = new[] { StaffRole } }),
        (_, "/users/{id}") => Parse(new { version = 1, email = "contractstaff@example.test",
            employeeCode = "contractstaff", fullName = "Nguyễn Văn Bình", phoneNumber = "0900000003", department = "Kho" }),
        (_, "/users/{id}/roles") => Parse(new { version = 1, roleIds = new[] { RoleId }, reason = "Điều chuyển" }),
        ("POST", "/roles") => Parse(new { sourceRoleId = StaffRole, code = "CLONED", name = "Vai trò nhân bản", description = "Kho" }),
        (_, "/roles/{id}") => Parse(new { version = 1, name = "Vai trò chỉnh sửa", description = "Kho" }),
        (_, "/roles/{id}/permissions") => Parse(new { version = 1, permissionIds = new[] { PermissionId } }),
        ("PUT", "/security-settings") => Parse(new { version = 1, value = Policy(), reason = "Cập nhật chính sách" }),
        _ => Parse(new { version = 1, reason = "Thao tác quản trị" })
    };

    public static JsonObject Policy(int minimum = 10) => Parse(new
    {
        passwordMinLength = minimum, passwordHistoryCount = 3, failedLoginLimit = 5,
        failedLoginWindowMinutes = 15, lockoutMinutes = 15, sessionIdleMinutes = 30, sessionMaxHours = 12,
        ipFailedLoginLimit = 100, ipFailedLoginLimitWithoutTurnstile = 10, ipBlockMinutes = 15, skipTurnstile = false,
        lockedAccountsAlertCount = 5, lockedAccountsAlertWindowMinutes = 15, resetCodesAlertCount = 10, alertGroupingMinutes = 30
    });

    public static JsonObject Parse(object value) => (JsonObject)System.Text.Json.JsonSerializer.SerializeToNode(value)!;

}
