using System.Net.Http.Json;

namespace Pwms.Integration.Tests.Contract;

public sealed partial class ErrorCodeContract(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    public static TheoryData<string, int> Cases => new()
    {
        { "BAD_REQUEST", 400 }, { "ANTIFORGERY_FAILED", 400 }, { "ORIGIN_NOT_ALLOWED", 403 },
        { "UNAUTHENTICATED", 401 }, { "FORBIDDEN", 403 }, { "NOT_FOUND", 404 },
        { "NOT_ACCEPTABLE", 406 }, { "METHOD_NOT_ALLOWED", 405 }, { "CONFLICT", 409 },
        { "DUPLICATE_VALUE", 409 }, { "VERSION_CONFLICT", 409 }, { "PAYLOAD_TOO_LARGE", 413 },
        { "UNSUPPORTED_MEDIA_TYPE", 415 }, { "VALIDATION_FAILED", 422 }, { "TOO_MANY_REQUESTS", 429 },
        { "SERVICE_UNAVAILABLE", 503 }, { "INTERNAL_ERROR", 500 },
        { "INVALID_CREDENTIALS", 401 }, { "INVALID_REFRESH_TOKEN", 401 }, { "INVALID_RESET_TOKEN", 422 },
        { "LAST_ADMIN", 409 }, { "REFRESH_ALREADY_ROTATED", 409 }, { "PASSWORD_POLICY", 422 },
        { "PASSWORD_REUSED", 422 }, { "EMAIL_VERIFICATION_REQUIRED", 403 },
        { "INVALID_CURRENT_PASSWORD", 422 }, { "INVALID_ROLE", 422 }, { "INVALID_PERMISSION", 422 },
        { "SELF_DEACTIVATION", 409 }, { "SYSTEM_ROLE", 409 }, { "OTP_INVALID_OR_EXPIRED", 422 },
        { "INVITATION_UNAVAILABLE", 409 }, { "INVALID_AVATAR", 422 }, { "INVALID_SPREADSHEET", 422 },
        { "IMPORT_ROWS_INVALID", 422 }, { "AUDIT_DATE_RANGE", 422 }, { "AUDIT_EXPORT_LIMIT", 422 },
        { "ACCOUNT_LOCKED", 423 }, { "ACCOUNT_DEACTIVATED", 401 }, { "TOO_MANY_FAILURES", 429 },
        { "TURNSTILE_FAILED", 422 }, { "MFA_REQUIRED", 403 }, { "LOGIN_STEP_INVALID", 401 }
    };

    [Theory, MemberData(nameof(Cases))]
    public async Task Error_code_is_observed_over_HTTP(string code, int status)
    {
        await using var env = await ContractEnvironment.Start(postgres, new(code == "MFA_REQUIRED", code == "TURNSTILE_FAILED" ? "secret" : null));
        using var admin = code is "MFA_REQUIRED" or "TURNSTILE_FAILED" ? env.Browser() : await env.Login();
        using var anon = env.Browser();
        var (response, fields, secrets) = await Witness(env, admin, anon, code);
        using (response)
        {
            var problem = await ContractAssert.Problem(response, status, code, fields, secrets);
            if (status is 423 or 429) ContractAssert.RetryAfter(response);
            if (code == "IMPORT_ROWS_INVALID")
            {
                var row = Assert.Single(problem.GetProperty("rowErrors").EnumerateArray());
                Assert.Equal(2, row.GetProperty("row").GetInt32());
                Assert.Equal("roles", row.GetProperty("column").GetString());
                Assert.Equal("INVALID_ROLE", row.GetProperty("code").GetString());
                ContractAssert.Vietnamese(row.GetProperty("message").GetString());
            }
        }
    }

    private static async Task<(HttpResponseMessage, string[], string[])> Witness(
        ContractEnvironment env, TestBrowser admin, TestBrowser anon, string code)
    {
        var post = HttpMethod.Post;
        switch (code)
        {
            case "BAD_REQUEST":
                return (await admin.Get("/users/not-a-guid"), ["id"], []);
            case "ANTIFORGERY_FAILED":
                return (await anon.Request(post, "/auth/login", JsonContent.Create(new { email = "staff@example.test", password = ContractAssert.Password })), [], []);
            case "ORIGIN_NOT_ALLOWED":
                return (await CustomRequest(env, anon, post, "/auth/logout", "Origin", "https://untrusted.example.test"), [], []);
            case "UNAUTHENTICATED":
                return (await anon.Get("/profile"), [], []);
            case "FORBIDDEN":
                using (var staff = await env.Login("contractstaff")) return (await staff.Get("/users"), [], []);
            case "NOT_FOUND":
                return (await admin.Get($"/users/{Guid.NewGuid()}"), [], []);
            case "NOT_ACCEPTABLE":
                return (await CustomRequest(env, anon, HttpMethod.Get, "/auth/antiforgery", "Accept", "application/xml"), [], []);
            case "METHOD_NOT_ALLOWED":
                return (await admin.Request(HttpMethod.Patch, "/profile"), [], []);
            case "CONFLICT":
            case "INTERNAL_ERROR":
            case "SERVICE_UNAVAILABLE":
                return (await DatabaseFault(env, admin, code), [], []);
            case "DUPLICATE_VALUE":
                return (await admin.Write(post, "/users", new
                {
                    email = "CONTRACTSTAFF@EXAMPLE.TEST", employeeCode = "CONTRACTSTAFF",
                    fullName = "Trùng định danh", department = "Kho", roleIds = new[] { env.StaffRole }
                }), ["email", "employeeCode"], []);
            case "VERSION_CONFLICT":
                await env.Identity.Sql("UPDATE iam.users SET version=2 WHERE id=@id", ("id", env.UserId));
                return (await env.Send(admin, ContractRoutes.Find("PUT", "/users/{id}")), [], []);
            case "PAYLOAD_TOO_LARGE":
                return (await admin.Request(HttpMethod.Put, "/profile/avatar",
                    ContractEnvironment.Upload(new byte[2 * 1024 * 1024 + 1], "large.png", "image/png"), await admin.Csrf()), [], []);
            case "UNSUPPORTED_MEDIA_TYPE":
                return (await admin.Request(post, "/users/import",
                    ContractEnvironment.Upload([1], "users.csv", "text/csv"), await admin.Csrf()), [], []);
            case "VALIDATION_FAILED":
                return (await admin.Get("/users?pageSize=201"), ["pageSize"], []);
            case "TOO_MANY_REQUESTS":
                return (await Cooldown(env), [], []);
            case "INVALID_CREDENTIALS":
                const string wrong = "InvalidPassword9032";
                return (await anon.Login("contractstaff", wrong), [], [wrong]);
            case "INVALID_REFRESH_TOKEN":
                anon.Cookie(TestBrowser.RefreshCookie, ContractAssert.InvalidToken, "/api/v1/auth");
                return (await anon.Write(post, "/auth/refresh"), [], [ContractAssert.InvalidToken]);
            case "INVALID_RESET_TOKEN":
                return (await env.Send(anon, ContractRoutes.Find("POST", "/auth/reset-password")), [], []);
            case "LAST_ADMIN":
                return (await admin.Write(HttpMethod.Put, $"/users/{env.AdminId}/roles",
                    new { version = 1, roleIds = new[] { env.StaffRole }, reason = "Điều chuyển" }), [], []);
            case "REFRESH_ALREADY_ROTATED":
                using (var original = await env.Login("contractstaff"))
                {
                    anon.CopyFrom(original);
                    var token = anon.Cookie(TestBrowser.RefreshCookie);
                    using var rotated = await original.Write(post, "/auth/refresh");
                    await ContractAssert.Success(rotated, 200);
                    return (await anon.Write(post, "/auth/refresh"), [], [token]);
                }
            default:
                return await IdentityWitness(env, admin, anon, code);
        }
    }

    private static async Task<HttpResponseMessage> DatabaseFault(ContractEnvironment env, TestBrowser browser, string code)
    {
        var state = code switch { "CONFLICT" => "40001", "SERVICE_UNAVAILABLE" => "08006", _ => "22000" };
        await env.Identity.Sql($"""
            CREATE FUNCTION iam.contract_write_failure() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'Contract database fault' USING ERRCODE='{state}'; END;
            $$;
            CREATE TRIGGER contract_write_failure BEFORE UPDATE ON iam.users
            FOR EACH ROW EXECUTE FUNCTION iam.contract_write_failure();
            """);
        return await env.Send(browser, ContractRoutes.Find("PUT", "/users/{id}"));
    }

    private static async Task<HttpResponseMessage> Cooldown(ContractEnvironment env)
    {
        await env.Identity.SeedUser("cooldown", "WAREHOUSE_STAFF", confirmed: false);
        using var browser = await env.Login("cooldown");
        return await browser.Write(HttpMethod.Post, "/auth/email-verification/send");
    }

    private static async Task<HttpResponseMessage> CustomRequest(ContractEnvironment env, TestBrowser browser,
        HttpMethod method, string path, string header, string value)
    {
        var csrf = method == HttpMethod.Get ? null : await browser.Csrf();
        return await env.Request(browser, method, path, header, value, csrf);
    }
}
