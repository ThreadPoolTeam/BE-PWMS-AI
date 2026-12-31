using System.Text.Json;
using Authentication.Application;
using Authentication.Domain;
using Authentication.Presentation;
using Microsoft.Extensions.Configuration;
using Pwms.Integration.Tests.Contract;

namespace Pwms.Integration.Tests;

public sealed class IdentityTwoStepTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Staff = "contractstaff";
    private const string Admin = "contractadmin";
    private const string Subject = "Mã đăng nhập";

    private Task<ContractEnvironment> Start() => ContractEnvironment.Start(postgres, new SignInProtection(TwoStep: true, TurnstileSecret: null));

    [Fact]
    public async Task Staff_enter_an_emailed_code_and_a_remembered_device_skips_it_for_30_days()
    {
        await using var env = await Start();
        using var browser = env.Browser();
        await RequireStep(browser, Staff, "EMAIL");
        Assert.Empty(browser.Cookie(TestBrowser.AccessCookie));
        await ContractAssert.Problem(await browser.Get("/profile"), 401, "UNAUTHENTICATED", []);

        await ContractAssert.Success(await Verify(browser, await Code(env, Staff), remember: true), 200);
        await ContractAssert.Success(await browser.Get("/profile"), 200);
        await ContractAssert.Success(await browser.Login(Staff), 200);

        // The device belongs to one account, and other devices still need a code.
        env.Identity.Clock.Advance(TimeSpan.FromMinutes(2));
        await env.Identity.SeedUser("colleague", "WAREHOUSE_STAFF");
        await RequireStep(browser, "colleague", "EMAIL");
        using var other = env.Browser();
        await RequireStep(other, Staff, "EMAIL");

        env.Identity.Clock.Advance(TimeSpan.FromDays(31));
        await RequireStep(browser, Staff, "EMAIL");
    }

    [Fact]
    public async Task Emailed_code_works_once_expires_and_belongs_to_the_browser_that_asked()
    {
        await using var env = await Start();
        using var browser = env.Browser();
        using var stranger = env.Browser();
        await RequireStep(browser, Staff, "EMAIL");
        var code = await Code(env, Staff);
        await ContractAssert.Problem(await Verify(stranger, code), 401, "LOGIN_STEP_INVALID", []);

        using var copy = env.Browser();
        copy.CopyFrom(browser);
        await ContractAssert.Success(await Verify(browser, code), 200);
        await ContractAssert.Problem(await Verify(copy, code), 401, "LOGIN_STEP_INVALID", []);

        env.Identity.Clock.Advance(TimeSpan.FromMinutes(2));
        using var late = env.Browser();
        await RequireStep(late, Staff, "EMAIL");
        code = await Code(env, Staff, 2);
        copy.CopyFrom(late);
        env.Identity.Clock.Advance(TimeSpan.FromMinutes(11));
        await ContractAssert.Problem(await Verify(copy, code), 401, "LOGIN_STEP_INVALID", []);
    }

    [Fact]
    public async Task Resending_replaces_the_code_and_signing_in_again_sends_no_second_mail()
    {
        await using var env = await Start();
        using var browser = env.Browser();
        await RequireStep(browser, Staff, "EMAIL");
        var first = await Code(env, Staff);
        await RequireStep(browser, Staff, "EMAIL");
        using var early = await browser.Write(HttpMethod.Post, "/auth/login/resend-code");
        await ContractAssert.Problem(early, 429, "TOO_MANY_REQUESTS", []);
        ContractAssert.RetryAfter(early);

        env.Identity.Clock.Advance(TimeSpan.FromSeconds(61));
        await ContractAssert.Success(await browser.Write(HttpMethod.Post, "/auth/login/resend-code"), 204);
        var second = await Code(env, Staff, 2);
        Assert.Equal(2, env.Identity.Mail.Count(Subject));
        await ContractAssert.Problem(await Verify(browser, first), 422, "OTP_INVALID_OR_EXPIRED", []);
        await ContractAssert.Success(await Verify(browser, second), 200);
    }

    [Fact]
    public async Task Wrong_codes_count_as_failed_logins_and_a_correct_password_does_not_reset_them()
    {
        await using var env = await Start();
        using var browser = env.Browser();
        await RequireStep(browser, Staff, "EMAIL");
        await Code(env, Staff);
        for (var attempt = 0; attempt < 3; attempt++)
            await ContractAssert.Problem(await Verify(browser, "AAAA-AAAA"), 422, "OTP_INVALID_OR_EXPIRED", []);
        await RequireStep(browser, Staff, "EMAIL");
        await ContractAssert.Problem(await Verify(browser, "AAAA-AAAA"), 422, "OTP_INVALID_OR_EXPIRED", []);
        await ContractAssert.Problem(await Verify(browser, "AAAA-AAAA"), 423, "ACCOUNT_LOCKED", []);
        using var other = env.Browser();
        await ContractAssert.Problem(await other.Login(Staff), 423, "ACCOUNT_LOCKED", []);
    }

    [Fact]
    public async Task Administrator_links_an_app_and_then_uses_app_or_recovery_codes()
    {
        await using var env = await Start();
        var clock = env.Identity.Clock;
        using var browser = env.Browser();
        await RequireStep(browser, Admin, "APP_SETUP");
        var mailed = await Code(env, Admin);
        await ContractAssert.Problem(await Verify(browser, mailed), 401, "LOGIN_STEP_INVALID", []);
        await ContractAssert.Problem(await Confirm(browser, "123456"), 401, "LOGIN_STEP_INVALID", []);

        var setup = await ContractAssert.Success(await Setup(browser, mailed), 200);
        var secret = setup.GetProperty("secret").GetString()!;
        var again = await ContractAssert.Success(await Setup(browser, mailed), 200);
        Assert.Equal(secret, again.GetProperty("secret").GetString());
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.login_challenges WHERE protected_secret LIKE '%'||@secret||'%'", ("secret", secret)));

        var firstCode = Totp.Code(secret, clock.GetUtcNow());
        var linked = await ContractAssert.Success(await Confirm(browser, firstCode), 200);
        var recovery = linked.GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!).ToArray();
        Assert.Equal(10, recovery.Distinct().Count());
        await ContractAssert.Success(await browser.Get("/users"), 200);

        // The code that linked the app cannot sign in a second time.
        await RequireStep(browser, Admin, "APP");
        await ContractAssert.Problem(await Verify(browser, firstCode), 422, "OTP_INVALID_OR_EXPIRED", []);
        clock.Advance(TimeSpan.FromSeconds(60));
        await ContractAssert.Success(await Verify(browser, Totp.Code(secret, clock.GetUtcNow()), remember: true), 200);

        // Remembering a device never applies to administrators.
        await RequireStep(browser, Admin, "APP");
        await ContractAssert.Success(await Verify(browser, recovery[0].ToLowerInvariant()), 200);
        await RequireStep(browser, Admin, "APP");
        await ContractAssert.Problem(await Verify(browser, recovery[0]), 422, "OTP_INVALID_OR_EXPIRED", []);
        await ContractAssert.Success(await Verify(browser, recovery[1]), 200);
        Assert.Equal(1, env.Identity.Mail.Count(Subject));
    }

    [Fact]
    public async Task Unverified_staff_keep_the_existing_verification_and_unverified_administrators_set_up_the_app()
    {
        await using var env = await Start();
        await env.Identity.SeedUser("newstaff", "WAREHOUSE_STAFF", confirmed: false);
        using var staff = await env.Login("newstaff");
        await ContractAssert.Problem(await staff.Get("/profile/sessions"), 403, "EMAIL_VERIFICATION_REQUIRED", []);

        await env.Identity.SeedUser("newadmin", "SYSTEM_ADMIN", confirmed: false);
        using var admin = env.Browser();
        await SetUpApp(env, admin, "newadmin");
        await ContractAssert.Success(await admin.Get("/users"), 200);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("email")]
    [InlineData("deactivate")]
    public async Task Account_changes_forget_remembered_devices(string change)
    {
        await using var env = await Start();
        using var admin = env.Browser();
        await SetUpApp(env, admin, Admin);
        using var staff = env.Browser();
        await RequireStep(staff, Staff, "EMAIL");
        await ContractAssert.Success(await Verify(staff, await Code(env, Staff), remember: true), 200);
        Assert.Equal(1L, await env.Identity.Sql("SELECT count(*) FROM iam.trusted_devices"));

        using var response = change switch
        {
            "password" => await staff.Write(HttpMethod.Put, "/profile/password", new
            {
                currentPassword = TestBrowser.Password, newPassword = ContractAssert.NewPassword, confirmPassword = ContractAssert.NewPassword
            }),
            "email" => await admin.Write(HttpMethod.Put, $"/users/{env.UserId}", new
            {
                version = 1, email = "moved@example.test", employeeCode = "NV01", fullName = "Nguyễn Văn An", department = "Kho", reason = "Đổi hộp thư"
            }),
            _ => await env.Send(admin, ContractRoutes.Find("POST", "/users/{id}/deactivate"))
        };
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.trusted_devices"));
    }

    [Fact]
    public async Task Another_administrator_can_reset_the_app_but_nobody_resets_their_own()
    {
        await using var env = await Start();
        var target = await env.Identity.SeedUser("second", "SYSTEM_ADMIN");
        using var admin = env.Browser();
        using var second = env.Browser();
        await SetUpApp(env, admin, Admin);
        await SetUpApp(env, second, "second");
        var version = await env.Identity.Sql("SELECT version FROM iam.users WHERE id=@id", ("id", target));

        await ContractAssert.Problem(await Reset(admin, env.AdminId, 1), 409, "CONFLICT", []);
        await ContractAssert.Problem(await Reset(admin, env.UserId, 1), 409, "CONFLICT", []);
        var view = await ContractAssert.Success(await Reset(admin, target, version!), 200);
        Assert.False(view.GetProperty("hasAuthenticatorApp").GetBoolean());
        await ContractAssert.Problem(await second.Get("/profile"), 401, "UNAUTHENTICATED", []);
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.recovery_codes WHERE user_id=@id", ("id", target)));
        Assert.Contains("Mất điện thoại", await env.Identity.Mail.WaitFor(Admin + "@example.test", "đặt lại xác thực 2 bước"));

        env.Identity.Clock.Advance(TimeSpan.FromMinutes(2));
        await RequireStep(second, "second", "APP_SETUP");
    }

    [Fact]
    public async Task Server_command_resets_the_only_administrator()
    {
        await using var env = await Start();
        using var admin = env.Browser();
        await SetUpApp(env, admin, Admin);

        Assert.Equal(1, await Run(env, Staff + "@example.test", "Mất điện thoại"));
        Assert.Equal(1, await Run(env, "missing@example.test", "Mất điện thoại"));
        Assert.Equal(1, await Run(env, Admin + "@example.test", " "));
        await ContractAssert.Success(await admin.Get("/profile"), 200);

        Assert.Equal(0, await Run(env, Admin + "@example.test", "Mất điện thoại"));
        await ContractAssert.Problem(await admin.Get("/profile"), 401, "UNAUTHENTICATED", []);
        env.Identity.Clock.Advance(TimeSpan.FromMinutes(2));
        await RequireStep(admin, Admin, "APP_SETUP");
        Assert.Equal("Mất điện thoại", await env.Identity.Sql("SELECT reason FROM audit.audit_events WHERE action='USER_TWO_STEP_RESET'"));
    }

    [Fact]
    public async Task Gaining_administrative_access_ends_sessions_that_did_not_use_the_app()
    {
        await using var env = await Start();
        using var admin = env.Browser();
        await SetUpApp(env, admin, Admin);
        using var staff = env.Browser();
        await RequireStep(staff, Staff, "EMAIL");
        await ContractAssert.Success(await Verify(staff, await Code(env, Staff), remember: true), 200);

        await ContractAssert.Success(await admin.Write(HttpMethod.Put, $"/users/{env.UserId}/roles", new
        {
            version = 1, roleIds = new[] { await env.Identity.RoleId("SYSTEM_ADMIN") }, reason = "Điều chuyển"
        }), 200);
        await ContractAssert.Problem(await staff.Get("/profile"), 401, "UNAUTHENTICATED", []);
        env.Identity.Clock.Advance(TimeSpan.FromMinutes(2));
        await RequireStep(staff, Staff, "APP_SETUP");
    }

    private static async Task RequireStep(TestBrowser browser, string name, string method)
    {
        using var response = await browser.Login(name);
        var problem = await ContractAssert.Problem(response, 403, "MFA_REQUIRED", []);
        Assert.Equal(method, problem.GetProperty("method").GetString());
        Assert.True(problem.TryGetProperty("expiresAt", out _));
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("__Secure-pwms-login="));
        foreach (var flag in new[] { "secure", "httponly", "samesite=strict", "path=/api/v1/auth" })
            Assert.Contains(flag, cookie, StringComparison.OrdinalIgnoreCase);
        ContractAssert.AssertNoSecrets(problem, [browser.Cookie("__Secure-pwms-login")]);
    }

    private static async Task<string> Code(ContractEnvironment env, string name, int occurrence = 1) =>
        ContractAssert.ExtractOtp(await env.Identity.Mail.WaitFor(name + "@example.test", Subject, occurrence));

    private static async Task SetUpApp(ContractEnvironment env, TestBrowser browser, string name)
    {
        await RequireStep(browser, name, "APP_SETUP");
        JsonElement setup = await ContractAssert.Success(await Setup(browser, await Code(env, name)), 200);
        var code = Totp.Code(setup.GetProperty("secret").GetString()!, env.Identity.Clock.GetUtcNow());
        await ContractAssert.Success(await Confirm(browser, code), 200);
    }

    private static async Task<int> Run(ContractEnvironment env, string email, string reason)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ResetTwoStep:Email"] = email, ["ResetTwoStep:Reason"] = reason
        }).Build();
        return await ResetTwoStepCommand.Run(env.Services, config, TextReader.Null, TextWriter.Null, TextWriter.Null);
    }

    private static Task<HttpResponseMessage> Verify(TestBrowser browser, string code, bool remember = false) =>
        browser.Write(HttpMethod.Post, "/auth/login/verify", new { code, rememberDevice = remember });
    private static Task<HttpResponseMessage> Setup(TestBrowser browser, string code) =>
        browser.Write(HttpMethod.Post, "/auth/login/authenticator", new { code });
    private static Task<HttpResponseMessage> Confirm(TestBrowser browser, string code) =>
        browser.Write(HttpMethod.Post, "/auth/login/authenticator/confirm", new { code });
    private static Task<HttpResponseMessage> Reset(TestBrowser browser, Guid id, object version) =>
        browser.Write(HttpMethod.Post, $"/users/{id}/reset-two-step", new { version, reason = "Mất điện thoại" });
}
