namespace Pwms.Integration.Tests.Contract;

public sealed partial class ErrorCodeContract
{
    private static async Task<(HttpResponseMessage, string[], string[])> IdentityWitness(
        ContractEnvironment env, TestBrowser admin, TestBrowser anon, string code)
    {
        switch (code)
        {
            case "ACCOUNT_LOCKED":
                await env.Identity.Sql("UPDATE iam.users SET lockout_end=now()+interval '10 minutes' WHERE id=@id", ("id", env.UserId));
                return (await anon.Login("contractstaff"), [], []);
            case "ACCOUNT_DEACTIVATED":
                await env.Identity.Sql("UPDATE iam.users SET is_active=false WHERE id=@id", ("id", env.UserId));
                return (await anon.Login("contractstaff"), [], []);
            case "TOO_MANY_FAILURES":
                await env.SetPolicy(new { ipFailedLoginLimit = 1 });
                using (await anon.Login("nobody")) return (await anon.Login("contractstaff"), [], []);
            case "TURNSTILE_FAILED":
            case "MFA_REQUIRED":
                return (await anon.Login("contractstaff"), [], []);
            case "LOGIN_STEP_INVALID":
                return (await env.Send(anon, ContractRoutes.Find("POST", "/auth/login/verify")), [], [ContractAssert.MailCode]);
            case "PASSWORD_POLICY":
                return (await admin.Write(HttpMethod.Put, "/profile/password", new
                {
                    currentPassword = ContractAssert.Password, newPassword = "Short7", confirmPassword = "Short7"
                }), ["newPassword"], ["Short7"]);
            case "PASSWORD_REUSED":
                return (await admin.Write(HttpMethod.Put, "/profile/password", new
                {
                    currentPassword = ContractAssert.Password, newPassword = ContractAssert.Password, confirmPassword = ContractAssert.Password
                }), ["newPassword"], []);
            case "EMAIL_VERIFICATION_REQUIRED":
                using (var gated = await env.LoginUnverified("settingsgate"))
                    return (await gated.Get("/users"), [], []);
            case "INVALID_CURRENT_PASSWORD":
                const string incorrect = "IncorrectCurrentP460";
                return (await admin.Write(HttpMethod.Put, "/profile/password", new
                {
                    currentPassword = incorrect, newPassword = ContractAssert.NewPassword, confirmPassword = ContractAssert.NewPassword
                }), ["currentPassword"], [incorrect]);
            case "INVALID_ROLE":
                return (await admin.Write(HttpMethod.Put, $"/users/{env.UserId}/roles",
                    new { version = 1, roleIds = new[] { Guid.NewGuid() }, reason = "Điều chuyển" }), [], []);
            case "INVALID_PERMISSION":
                return (await admin.Write(HttpMethod.Put, $"/roles/{env.RoleId}/permissions",
                    new { version = 1, permissionIds = new[] { Guid.NewGuid() } }), [], []);
            case "SELF_DEACTIVATION":
                return (await env.Send(admin, ContractRoutes.Find("POST", "/users/{id}/deactivate"),
                    $"/users/{env.AdminId}/deactivate"), [], []);
            case "SYSTEM_ROLE":
                return (await env.Send(admin, ContractRoutes.Find("POST", "/roles/{id}/deactivate"),
                    $"/roles/{env.StaffRole}/deactivate"), [], []);
            case "OTP_INVALID_OR_EXPIRED":
                return (await anon.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp",
                    new { email = "missing@example.test", otp = ContractAssert.MailCode }), [], [ContractAssert.MailCode]);
            case "INVITATION_UNAVAILABLE":
                return (await env.Send(admin, ContractRoutes.Find("POST", "/users/{id}/resend-invitation")), [], []);
            case "INVALID_AVATAR":
                return (await admin.Request(HttpMethod.Put, "/profile/avatar",
                    ContractEnvironment.Upload([0, 1, 2], "invalid.png", "image/png"), await admin.Csrf()), [], []);
            case "INVALID_SPREADSHEET":
                return (await admin.Request(HttpMethod.Post, "/users/import",
                    ContractEnvironment.Upload([0, 1, 2], "invalid.xlsx", ContractEnvironment.Spreadsheet), await admin.Csrf()), [], []);
            case "IMPORT_ROWS_INVALID":
                return (await admin.Request(HttpMethod.Post, "/users/import?dryRun=false",
                    ContractEnvironment.Workbook(invalid: true), await admin.Csrf()), ["rows[2].roles"], []);
            case "AUDIT_DATE_RANGE":
                return (await admin.Get("/audit-events/summary?day=9999-12-31"), [], []);
            case "AUDIT_EXPORT_LIMIT":
                await env.Identity.Sql("""
                    INSERT INTO audit.audit_events (id,occurred_at,action,target_type,succeeded,trace_id)
                    SELECT uuidv7(),now(),'CONTRACT_CHECK','USER',true,'limit-case' FROM generate_series(1,10001)
                    """);
                return (await admin.Get("/audit-events/export"), [], []);
            default:
                throw new ArgumentOutOfRangeException(nameof(code), code, "Missing HTTP witness");
        }
    }
}
