using System.Net;
using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pwms.Integration.Tests.Contract;

namespace Pwms.Integration.Tests;

public sealed class IdentityAlertTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Admin = "contractadmin@example.test";
    private const string Staff = "contractstaff@example.test";

    [Fact]
    public async Task Owner_is_told_about_a_lock_once_a_day_and_about_password_changes()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        await env.SetPolicy(new { failedLoginLimit = 1 });
        using var browser = env.Browser("198.51.100.20");
        await ContractAssert.Problem(await browser.Login("contractstaff", "Wrong-password12"), 423, "ACCOUNT_LOCKED", []);
        var lockMail = WebUtility.HtmlDecode(await env.Identity.Mail.WaitFor(Staff, "đang bị tạm khóa"));
        Assert.Contains("198.51.100.20", lockMail);
        Assert.DoesNotContain("Wrong-password12", lockMail);

        env.Identity.Clock.Advance(TimeSpan.FromMinutes(16));
        await ContractAssert.Problem(await browser.Login("contractstaff", "Wrong-password12"), 423, "ACCOUNT_LOCKED", []);
        env.Identity.Clock.Advance(TimeSpan.FromMinutes(16));

        using var staff = await env.Login("contractstaff");
        await ContractAssert.Success(await staff.Write(HttpMethod.Put, "/profile/password", new
        {
            currentPassword = TestBrowser.Password, newPassword = ContractAssert.NewPassword, confirmPassword = ContractAssert.NewPassword
        }), 204);
        var changed = await env.Identity.Mail.WaitFor(Staff, "Mật khẩu 2TY của bạn đã được thay đổi");
        Assert.DoesNotContain(ContractAssert.NewPassword, changed);
        Assert.Equal(1, env.Identity.Mail.Count("đang bị tạm khóa"));
    }

    [Fact]
    public async Task Resetting_a_password_tells_the_owner_but_the_first_password_does_not()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = env.Browser();
        var body = ContractEnvironment.Parse(new
        {
            resetToken = await EndpointContract.ValidResetToken(env), newPassword = ContractAssert.NewPassword, confirmPassword = ContractAssert.NewPassword
        });
        await ContractAssert.Success(await env.Send(browser, ContractRoutes.Find("POST", "/auth/reset-password"), body: body), 204);
        await env.Identity.Mail.WaitFor(Staff, "Mật khẩu 2TY của bạn đã được đặt lại");

        using var admin = await env.Login();
        await ContractAssert.Success(await env.Send(admin, ContractRoutes.Find("POST", "/users")), 201);
        var invitation = await env.Identity.Mail.WaitFor("created@example.test", "đã được tạo");
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Activate(invitation, ContractAssert.NewPassword)).StatusCode);
        Assert.Equal(1L, await env.Identity.Sql("SELECT count(*) FROM infra.outbox WHERE event_type='SECURITY_NOTICE'"));
    }

    [Fact]
    public async Task Administrators_and_support_hear_about_permission_and_settings_changes_every_time()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        await env.Identity.SeedUser("gone", "SYSTEM_ADMIN", active: false);
        using var admin = await env.Login();
        var role = await env.Identity.RoleId("SYSTEM_ADMIN");
        await ContractAssert.Success(await SetRole(admin, env.UserId, 1, role), 200);
        var granted = WebUtility.HtmlDecode(await env.Identity.Mail.WaitFor(Admin, "quyền quản trị thay đổi"));
        Assert.Contains("được cấp quyền", granted);
        Assert.Contains("contractadmin", granted);
        await env.Identity.Mail.WaitFor("pwms.ai.system@gmail.com", "quyền quản trị thay đổi");

        await ContractAssert.Success(await SetRole(admin, env.UserId, 2, env.StaffRole), 200);
        await env.Identity.Mail.WaitFor(Admin, "quyền quản trị thay đổi", 2);
        await env.Identity.Mail.WaitFor(Staff, "Quyền quản trị 2TY của bạn đã thay đổi");

        // Ordinary role changes are not worth a mail.
        await ContractAssert.Success(await SetRole(admin, env.UserId, 3, env.RoleId), 200);

        var body = env.Json(ContractRoutes.Find("PUT", "/security-settings"));
        body["value"]!["lockoutMinutes"] = 20;
        await ContractAssert.Success(await env.Send(admin, ContractRoutes.Find("PUT", "/security-settings"), body: body), 200);
        Assert.Contains("Thời gian khóa tài khoản (phút): 15 thành 20.",
            WebUtility.HtmlDecode(await env.Identity.Mail.WaitFor(Admin, "cấu hình bảo mật thay đổi")));
        Assert.Equal(3L, await env.Identity.Sql("SELECT count(*) FROM iam.security_alerts WHERE sent_at IS NOT NULL"));
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM infra.outbox WHERE payload->>'email'='gone@example.test'"));
    }

    [Fact]
    public async Task Many_locked_accounts_send_one_mail_now_and_a_summary_later()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        await env.SetPolicy(new { failedLoginLimit = 1, lockedAccountsAlertCount = 2, alertGroupingMinutes = 30 });
        foreach (var name in new[] { "first", "second", "third", "fourth" })
        {
            await env.Identity.SeedUser(name, "WAREHOUSE_STAFF");
            using var browser = env.Browser();
            await ContractAssert.Problem(await browser.Login(name, "Wrong-password12"), 423, "ACCOUNT_LOCKED", []);
        }
        await env.Identity.Mail.WaitFor(Admin, "nhiều tài khoản bị khóa");
        await Maintain(env);
        Assert.Equal(2L, await env.Identity.Sql("SELECT count(*) FROM iam.security_alerts WHERE sent_at IS NULL"));

        env.Identity.Clock.Advance(TimeSpan.FromMinutes(31));
        await Maintain(env);
        var summary = WebUtility.HtmlDecode(await env.Identity.Mail.WaitFor(Admin, "nhiều tài khoản bị khóa", 2));
        Assert.Contains("third", summary);
        Assert.Contains("fourth", summary);
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.security_alerts WHERE sent_at IS NULL"));
    }

    [Fact]
    public async Task Blocked_addresses_and_many_reset_codes_raise_alerts()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        await env.SetPolicy(new { ipFailedLoginLimit = 1, resetCodesAlertCount = 2 });
        using var browser = env.Browser("198.51.100.9");
        await ContractAssert.Problem(await browser.Login("nobody"), 401, "INVALID_CREDENTIALS", []);
        Assert.Contains("198.51.100.9", await env.Identity.Mail.WaitFor(Admin, "địa chỉ IP bị chặn"));

        for (var request = 1; request <= 2; request++)
        {
            await ContractAssert.Success(await browser.Write(HttpMethod.Post, "/auth/forgot-password", new { email = Staff }), 204);
            await env.Identity.Mail.WaitFor(Staff, "Mã đặt lại", request);
            env.Identity.Clock.Advance(TimeSpan.FromMinutes(2));
        }
        Assert.Contains(Staff, await env.Identity.Mail.WaitFor(Admin, "nhiều mã đặt lại mật khẩu"));
    }

    [Fact]
    public async Task Maintenance_removes_old_sign_in_records_only()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        _ = env.Services;
        var now = env.Identity.Clock.GetUtcNow();
        foreach (var (key, age) in new[] { ("old", 25), ("new", 1) })
            await env.Identity.Sql("""
                INSERT INTO iam.login_failures (kind,key_hash,updated_at) VALUES ('IP',@hash,@at);
                INSERT INTO iam.login_challenges (id,user_id,hash,method,failed_attempts,created_at,expires_at) VALUES (uuidv7(),@user,@hash,'APP',0,@at,@at)
                """, ("hash", Secrets.HashToken(key)), ("at", now.AddHours(-age)), ("user", env.UserId));
        await Maintain(env);
        Assert.Equal(1L, await env.Identity.Sql("SELECT count(*) FROM iam.login_failures"));
        Assert.Equal(1L, await env.Identity.Sql("SELECT count(*) FROM iam.login_challenges"));
    }

    private static Task Maintain(ContractEnvironment env) =>
        env.Services.GetServices<IHostedService>().OfType<SecurityMaintenanceWorker>().Single().RunOnce(CancellationToken.None);

    private static Task<HttpResponseMessage> SetRole(TestBrowser admin, Guid user, int version, Guid role) =>
        admin.Write(HttpMethod.Put, $"/users/{user}/roles", new { version, roleIds = new[] { role }, reason = "Điều chuyển" });
}
