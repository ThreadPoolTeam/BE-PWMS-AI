using System.Text.Json;
using Pwms.Integration.Tests.Contract;

namespace Pwms.Integration.Tests;

public sealed class IdentityLoginLockTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Wrong = "Wrong-password12";

    [Theory]
    [InlineData("contractstaff")]
    [InlineData("nobody")]
    public async Task Fifth_failure_locks_known_and_unknown_addresses_alike(string name)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = env.Browser();
        for (var attempt = 0; attempt < 4; attempt++)
            await ContractAssert.Problem(await browser.Login(name, Wrong), 401, "INVALID_CREDENTIALS", []);

        var locked = await browser.Login(name, Wrong);
        var title = (await ContractAssert.Problem(locked, 423, "ACCOUNT_LOCKED", [])).GetProperty("title").GetString();
        Assert.Equal("Tài khoản tạm khóa do nhập sai nhiều lần. Vui lòng thử lại sau 15 phút", title);
        Assert.InRange(locked.Headers.RetryAfter!.Delta!.Value, TimeSpan.FromMinutes(14.5), TimeSpan.FromMinutes(15));

        // The right password gives the same answer, so a lock tells an attacker nothing about the password.
        using var other = env.Browser();
        await ContractAssert.Problem(await other.Login(name), 423, "ACCOUNT_LOCKED", []);
        await ContractAssert.Problem(await other.Login(name.ToUpperInvariant(), Wrong), 423, "ACCOUNT_LOCKED", []);

        env.Identity.Clock.Advance(TimeSpan.FromMinutes(16));
        using var after = await other.Login(name);
        if (name == "nobody") await ContractAssert.Problem(after, 401, "INVALID_CREDENTIALS", []);
        else await ContractAssert.Success(after, 200);
    }

    [Fact]
    public async Task Deactivated_account_is_named_only_to_someone_with_the_password()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var admin = await env.Login();
        using var signedIn = await env.Login("contractstaff");
        await ContractAssert.Success(await env.Send(admin, ContractRoutes.Find("POST", "/users/{id}/deactivate")), 200);

        await ContractAssert.Problem(await signedIn.Write(HttpMethod.Post, "/auth/refresh"), 401, "ACCOUNT_DEACTIVATED", []);
        using var browser = env.Browser();
        await ContractAssert.Problem(await browser.Login("contractstaff", Wrong), 401, "INVALID_CREDENTIALS", []);
        await ContractAssert.Problem(await browser.Login("contractstaff"), 401, "ACCOUNT_DEACTIVATED", []);
    }

    [Fact]
    public async Task Session_ended_for_another_reason_does_not_report_a_later_deactivation()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var signedIn = await env.Login("contractstaff");
        await env.Identity.Sql("""
            UPDATE iam.user_sessions SET revoked_at=now(),revocation_reason='PASSWORD_CHANGED' WHERE user_id=@id;
            UPDATE iam.users SET is_active=false WHERE id=@id
            """, ("id", env.UserId));
        await ContractAssert.Problem(await signedIn.Write(HttpMethod.Post, "/auth/refresh"), 401, "INVALID_REFRESH_TOKEN", []);
    }

    [Theory]
    [InlineData("198.51.100.4", "198.51.100.4", "198.51.100.5")]
    [InlineData("2001:db8:7:1::a", "2001:db8:7:1:ffff::b", "2001:db8:7:2::a")]
    public async Task Address_with_too_many_failures_is_blocked_for_every_account(string ip, string sameNetwork, string otherNetwork)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        await env.SetPolicy(new { ipFailedLoginLimit = 4, ipBlockMinutes = 15 });
        using var browser = env.Browser(ip);
        await ContractAssert.Problem(await browser.Login("one", Wrong), 401, "INVALID_CREDENTIALS", []);
        await ContractAssert.Problem(await browser.Login("two", Wrong), 401, "INVALID_CREDENTIALS", []);
        await ContractAssert.Success(await browser.Login("contractstaff"), 200);
        await ContractAssert.Problem(await browser.Login("three", Wrong), 401, "INVALID_CREDENTIALS", []);
        await ContractAssert.Problem(await browser.Login("four", Wrong), 401, "INVALID_CREDENTIALS", []);

        using var neighbour = env.Browser(sameNetwork);
        using var blocked = await neighbour.Login("contractstaff");
        await ContractAssert.Problem(blocked, 429, "TOO_MANY_FAILURES", []);
        ContractAssert.RetryAfter(blocked);
        using var elsewhere = env.Browser(otherNetwork);
        await ContractAssert.Success(await elsewhere.Login("contractstaff"), 200);

        env.Identity.Clock.Advance(TimeSpan.FromMinutes(16));
        await ContractAssert.Success(await neighbour.Login("contractstaff"), 200);
    }

    [Fact]
    public async Task Parallel_failures_are_all_counted()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        var browsers = Enumerable.Range(0, 5).Select(_ => env.Browser()).ToArray();
        var answers = await Task.WhenAll(browsers.Select(b => b.Login("contractstaff", Wrong)));
        Assert.Equal(4, answers.Count(a => (int)a.StatusCode == 401));
        Assert.Equal(1, answers.Count(a => (int)a.StatusCode == 423));
        foreach (var browser in browsers) browser.Dispose();
    }

    [Fact]
    public async Task Last_active_system_administrator_cannot_be_removed_even_when_a_role_grants_the_same_permissions()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        var second = await env.Identity.SeedUser("second", "SYSTEM_ADMIN");
        await env.Identity.Sql("""
            INSERT INTO iam.role_permissions SELECT @role,id FROM iam.permissions;
            INSERT INTO iam.user_roles VALUES (@user,@role)
            """, ("role", env.RoleId), ("user", env.UserId));
        using var staff = await env.Login("contractstaff");
        var demote = (Guid id) => staff.Write(HttpMethod.Put, $"/users/{id}/roles",
            new { version = 1, roleIds = new[] { env.StaffRole }, reason = "Điều chuyển" });

        await ContractAssert.Success(await demote(second), 200);
        await ContractAssert.Problem(await demote(env.AdminId), 409, "LAST_ADMIN", []);
        await ContractAssert.Problem(await staff.Write(HttpMethod.Post, $"/users/{env.AdminId}/deactivate",
            new { version = 1, reason = "Nghỉ việc" }), 409, "LAST_ADMIN", []);
    }

    [Theory]
    [InlineData("fullName", "Nguyễn Văn 2", false)]
    [InlineData("fullName", "A", false)]
    [InlineData("fullName", "<b>An</b>", false)]
    [InlineData("fullName", "Y Đôn-Êban", true)]
    [InlineData("fullName", "Nguye\u0302\u0303n An", true)]
    [InlineData("fullName", "O'Brien Jr.", true)]
    [InlineData("department", "123", false)]
    [InlineData("department", "Kho @1", false)]
    [InlineData("department", "Kho 1 (Lạnh) & Bãi", true)]
    [InlineData("employeeCode", "---", false)]
    [InlineData("employeeCode", "NV-01", true)]
    public async Task Names_departments_and_codes_follow_the_same_rules_when_created_and_edited(string field, string value, bool valid)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var admin = await env.Login();
        foreach (var (method, path) in new[] { ("POST", "/users"), ("PUT", "/users/{id}") })
        {
            var route = ContractRoutes.Find(method, path);
            var body = env.Json(route);
            body[field] = field == "employeeCode" && valid ? value + method : value;
            using var response = await env.Send(admin, route, body: body);
            if (valid) await ContractAssert.Success(response, route.Status);
            else await ContractAssert.Problem(response, 422, "VALIDATION_FAILED", [field]);
        }
    }

    [Fact]
    public async Task Common_password_is_refused_when_changing_it()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var staff = await env.Login("contractstaff");
        using var response = await staff.Write(HttpMethod.Put, "/profile/password",
            new { currentPassword = TestBrowser.Password, newPassword = "Password@2026", confirmPassword = "Password@2026" });
        await ContractAssert.Problem(response, 422, "PASSWORD_POLICY", ["newPassword"]);
    }

    [Fact]
    public async Task Without_two_step_login_the_answer_keeps_its_old_shape()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = env.Browser();
        var view = await ContractAssert.Success(await browser.Login("contractadmin"), 200);
        Assert.Equal(JsonValueKind.True, view.GetProperty("emailConfirmed").ValueKind);
        Assert.Empty(browser.Cookie("__Secure-pwms-login"));
    }
}
