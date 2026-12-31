using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pwms.Integration.Tests.Contract;

public sealed class BodyBoundaryContract(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly string LongEmail =
        new string('a', 64) + "@" + new string('b', 63) + "." + new string('c', 63) + "." + new string('d', 61);

    // 32 characters, the most a phone number may have, still read as +84905123456.
    private const string LongPhone = "+84" + "                  " + "905 123 456";
    private const string StoredPhone = "+84905123456";

    public static IEnumerable<object[]> BoundaryRoutes => ContractRoutes.All
        .Where(route => route.Body == BodyKind.Json && !route.Path.StartsWith("/auth/login/") && route.Path is not
            ("/auth/forgot-password/verify-otp" or "/auth/email-verification/confirm" or "/auth/two-step/recovery-codes" or "/users/{id}/roles" or "/users/{id}/reset-two-step" or "/roles/{id}/permissions"))
        .Select(route => new object[] { route.Method, route.Path });

    [Theory, MemberData(nameof(BoundaryRoutes))]
    public async Task Documented_upper_boundaries_and_whitespace_rules(string method, string path)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        var route = ContractRoutes.Find(method, path);
        using var browser = path.StartsWith("/auth/") ? env.Browser() : await env.Login();
        var body = env.Json(route);
        switch (path)
        {
            case "/auth/login":
                var password = " " + new string('p', 125) + "5 ";
                var id = await env.Identity.SeedUser("boundary", "WAREHOUSE_STAFF", password);
                await env.Identity.Sql("UPDATE iam.users SET email=@email,normalized_email=upper(@email) WHERE id=@id",
                    ("email", LongEmail), ("id", id));
                body["email"] = $" {LongEmail} ";
                body["password"] = password;
                break;
            case "/auth/forgot-password":
                body["email"] = $" {LongEmail} ";
                await env.Identity.Sql("UPDATE iam.users SET email=@email,normalized_email=upper(@email) WHERE id=@id",
                    ("email", LongEmail), ("id", env.UserId));
                break;
            case "/auth/reset-password":
                body["resetToken"] = await EndpointContract.ValidResetToken(env);
                goto case "/profile/password";
            case "/profile/password":
                var newPassword = " " + new string('n', 125) + "5 ";
                body["newPassword"] = newPassword;
                body["confirmPassword"] = newPassword;
                break;
            case "/users":
            case "/users/{id}":
                body["employeeCode"] = Span('E', 32);
                body["phoneNumber"] = LongPhone;
                body["department"] = Span('D', 100);
                body["fullName"] = Span('F', 150);
                body["email"] = $" {LongEmail} ";
                if (path == "/users/{id}") body["reason"] = Span('R', 500);
                break;
            case "/roles":
            case "/roles/{id}":
                body["name"] = Span('N', 100);
                body["description"] = Span('D', 500);
                if (path == "/roles") body["code"] = Span('C', 64);
                break;
            case "/profile":
                body["phoneNumber"] = LongPhone;
                break;
            case "/users/{id}/activate":
                await env.Identity.Sql("UPDATE iam.users SET is_active=false WHERE id=@id", ("id", env.UserId));
                goto default;
            case "/roles/{id}/activate":
                await env.Identity.Sql("UPDATE iam.roles SET is_active=false WHERE id=@id", ("id", env.RoleId));
                goto default;
            case "/users/{id}/resend-invitation":
                await env.Identity.Sql("""
                    UPDATE iam.users SET activated_at=NULL WHERE id=@id;
                    UPDATE iam.account_invitations SET queued_at=now()-interval '2 minutes' WHERE user_id=@id
                    """, ("id", env.UserId));
                goto default;
            case "/security-settings":
                body["value"] = ContractEnvironment.Parse(new
                {
                    passwordMinLength = 128, passwordHistoryCount = 12, failedLoginLimit = 5,
                    failedLoginWindowMinutes = 60, lockoutMinutes = 60, sessionIdleMinutes = 30, sessionMaxHours = 12
                });
                goto default;
            default:
                body["reason"] = Span('R', 500);
                break;
        }

        using var response = await env.Send(browser, route, body: body);
        var view = await ContractAssert.Success(response, route.Status);
        if (path == "/auth/forgot-password")
            await env.Identity.Mail.WaitFor(LongEmail, "Mã đặt lại");
        if (path is "/auth/reset-password" or "/profile/password")
        {
            var actor = path.StartsWith("/auth/") ? "contractstaff" : "contractadmin";
            using var check = await browser.Login(actor, body["newPassword"]!.GetValue<string>());
            await ContractAssert.Success(check, 200);
        }
        foreach (var field in body.Where(item => item.Value is JsonValue atom && atom.TryGetValue<string>(out _)))
            if (view.ValueKind == JsonValueKind.Object && view.TryGetProperty(field.Key, out var actual) &&
                field.Key != "code")
                Assert.Equal(field.Key == "phoneNumber" ? StoredPhone : field.Value!.GetValue<string>().Trim(), actual.GetString());
        if (path == "/security-settings")
            Assert.Equal(128, view.GetProperty("value").GetProperty("passwordMinLength").GetInt32());
    }

    [Theory]
    [InlineData("PUT", "/profile", "phoneNumber")]
    [InlineData("PUT", "/users/{id}", "phoneNumber")]
    [InlineData("POST", "/users", "phoneNumber")]
    [InlineData("PUT", "/roles/{id}", "description")]
    [InlineData("POST", "/roles", "description")]
    public async Task Optional_fields_accept_missing_null_empty_and_whitespace(string method, string path, string field)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var admin = await env.Login();
        var route = ContractRoutes.Find(method, path);
        var variants = new string?[] { null, null, "", "   " };
        for (var index = 0; index < variants.Length; index++)
        {
            var body = env.Json(route);
            if (index == 0) body.Remove(field);
            else body[field] = variants[index];

            if (method == "PUT") body["version"] = 1 + index;
            if (path == "/roles") { body["code"] = $"CLONED{index}"; body["name"] = $"Vai trò {index}"; }
            if (path == "/users")
            {
                body["employeeCode"] = $"BOUND{index}";
                body["email"] = $"boundary{index}@example.test";
            }

            using var response = await env.Send(admin, route, body: body);
            var view = await ContractAssert.Success(response, route.Status);
            Assert.Equal(JsonValueKind.Null, view.GetProperty(field).ValueKind);
        }
    }

    [Fact]
    public async Task Minimum_security_policy_is_accepted()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = await env.Login();
        var route = ContractRoutes.Find("PUT", "/security-settings");
        var body = env.Json(route);
        body["value"] = ContractEnvironment.Parse(new
        {
            passwordMinLength = 10, passwordHistoryCount = 3, failedLoginLimit = 1,
            failedLoginWindowMinutes = 15, lockoutMinutes = 15, sessionIdleMinutes = 1, sessionMaxHours = 1
        });
        body["reason"] = "A";
        using var response = await env.Send(browser, route, body: body);
        var view = await ContractAssert.Success(response, 200);
        Assert.Equal(2, view.GetProperty("version").GetInt32());
        Assert.Equal(1, view.GetProperty("value").GetProperty("sessionIdleMinutes").GetInt32());
        Assert.Equal(2L, await env.Identity.Sql("SELECT count(*) FROM iam.settings WHERE key='security'"));
    }

    private static string Span(char character, int length) => $" {new string(character, length)} ";
}
