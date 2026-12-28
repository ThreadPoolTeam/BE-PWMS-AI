using System.Net;
using System.Text.RegularExpressions;
using Authentication.Application;

namespace Pwms.Integration.Tests;

public sealed class IdentityRereviewTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string NewPassword = "Fresh-Warehouse-72";

    [Fact]
    public async Task Logout_with_an_older_refresh_token_ends_the_session_after_two_rotations()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var refreshed = api.Browser();
        using var loggedOut = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await refreshed.Login("staff")).StatusCode);
        await refreshed.Csrf();
        loggedOut.CopyFrom(refreshed);
        api.Clock.Advance(TimeSpan.FromMinutes(16));
        for (var rotation = 0; rotation < 2; rotation++)
            Assert.Equal(HttpStatusCode.OK, (await refreshed.Write(HttpMethod.Post, "/auth/refresh")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await loggedOut.Write(HttpMethod.Post, "/auth/logout")).StatusCode);
        await TestBrowser.Code(await refreshed.Get("/profile"), 401, "UNAUTHENTICATED");
        await TestBrowser.Code(await refreshed.Write(HttpMethod.Post, "/auth/refresh"), 401, "INVALID_REFRESH_TOKEN");
    }

    [Fact]
    public async Task Pending_invitation_does_not_replace_a_password_the_owner_has_already_reset()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        var id = await api.SeedUser("second", "SYSTEM_ADMIN", activated: false);
        using var admin = api.Browser();
        using var owner = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        api.Mail.BeforeSend = (_, _) => throw new IOException("test SMTP disconnect");
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Put, $"/users/{id}", new
        {
            version = 1, email = "moved@example.test", employeeCode = "second", fullName = "second", department = "Kho", reason = "Đổi email"
        })).StatusCode);
        await WaitForState(api, "ACCOUNT_INVITATION", "PENDING", 1);

        var resetToken = await ResetToken(api, id);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Write(HttpMethod.Post, "/auth/reset-password",
            new { resetToken, newPassword = NewPassword, confirmPassword = NewPassword })).StatusCode);
        api.Mail.BeforeSend = null;
        api.Clock.Advance(TimeSpan.FromMinutes(2));
        await WaitForState(api, "ACCOUNT_INVITATION", "SKIPPED", 2);

        Assert.Equal(0, api.Mail.Count("đã được tạo"));
        Assert.Equal(true, await api.Sql("SELECT activated_at IS NOT NULL FROM iam.users WHERE id=@id", ("id", id)));
        Assert.Equal(HttpStatusCode.OK, (await owner.Login("moved@example.test", NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Reactivation_sends_a_new_invitation_when_the_previous_one_was_never_delivered()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var admin = api.Browser();
        using var guest = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        api.Mail.BeforeSend = (_, _) => throw new IOException("test SMTP disconnect");
        var created = await admin.Write(HttpMethod.Post, "/users", new
        {
            email = "invite@example.test", employeeCode = "0010", fullName = "Nhân viên",
            department = "Kho", roleIds = new[] { await api.RoleId("WAREHOUSE_STAFF") }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var path = $"/users/{(await TestBrowser.Json(created)).GetProperty("id").GetGuid()}";
        await WaitForState(api, "ACCOUNT_INVITATION", "PENDING", 1);

        foreach (var action in new[] { "/deactivate", "/activate" })
        {
            var version = (await TestBrowser.Json(await admin.Get(path))).GetProperty("version").GetInt32();
            if (action == "/activate") api.Mail.BeforeSend = null;
            Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Post, path + action,
                new { version, reason = "Kiểm tra" })).StatusCode);
        }

        var body = await api.Mail.WaitFor("invite@example.test", "đã được tạo");
        Assert.Equal(HttpStatusCode.NoContent, (await guest.Activate(body, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guest.Login("invite", NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Email_verification_that_revokes_another_session_also_retires_recovery_data()
    {
        await using var api = await postgres.IsolatedApi();
        var id = await api.SeedUser("staff", "WAREHOUSE_STAFF", confirmed: false);
        using var proven = api.Browser();
        using var other = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await proven.Login("staff")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.Login("staff")).StatusCode);
        var resetToken = await ResetToken(api, id);
        var otp = Regex.Match(await api.Mail.WaitFor("staff@example.test", "Mã xác thực email"), @"\b[0-9]{6}\b").Value;
        Assert.Equal(HttpStatusCode.NoContent,
            (await proven.Write(HttpMethod.Post, "/auth/email-verification/confirm", new { otp })).StatusCode);

        await TestBrowser.Code(await other.Write(HttpMethod.Post, "/auth/reset-password",
            new { resetToken, newPassword = NewPassword, confirmPassword = NewPassword }), 422, "INVALID_RESET_TOKEN");
        Assert.Equal(HttpStatusCode.OK, (await proven.Get("/profile")).StatusCode);
    }

    [Fact]
    public async Task Otp_retry_is_skipped_when_the_email_now_belongs_to_another_account()
    {
        await using var api = await postgres.IsolatedApi();
        var first = await api.SeedUser("first", "WAREHOUSE_STAFF");
        var second = await api.SeedUser("second", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        api.Mail.BeforeSend = (_, _) => throw new IOException("test SMTP disconnect");
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Write(HttpMethod.Post, "/auth/forgot-password",
            new { email = "first@example.test" })).StatusCode);
        await WaitForState(api, "PASSWORD_RESET_REQUESTED", "PENDING", 1);
        await api.Sql("UPDATE iam.users SET email='x@example.test',normalized_email='X@EXAMPLE.TEST' WHERE id=@id", ("id", first));
        await api.Sql("UPDATE iam.users SET email='first@example.test',normalized_email='FIRST@EXAMPLE.TEST' WHERE id=@id", ("id", second));

        api.Mail.BeforeSend = null;
        api.Clock.Advance(TimeSpan.FromMinutes(2));
        await WaitForState(api, "PASSWORD_RESET_REQUESTED", "SKIPPED", 2);
        Assert.Equal(0, api.Mail.Count("Mã đặt lại"));
    }

    [Fact]
    public async Task Retried_otp_mail_states_the_remaining_lifetime()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        string? firstBody = null;
        api.Mail.BeforeSend = (message, _) =>
        {
            if (Interlocked.CompareExchange(ref firstBody, message.Body, null) is null)
                throw new IOException("test SMTP disconnect");
            return Task.CompletedTask;
        };
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Write(HttpMethod.Post, "/auth/forgot-password",
            new { email = "staff@example.test" })).StatusCode);
        await WaitForState(api, "PASSWORD_RESET_REQUESTED", "PENDING", 1);
        api.Clock.Advance(TimeSpan.FromMinutes(3));

        var retried = await api.Mail.WaitFor("staff@example.test", "Mã đặt lại");
        Assert.Contains("10 phút", firstBody);
        Assert.Matches(@"có hiệu lực [67] phút", retried);
    }

    [Fact]
    public async Task Restoring_an_empty_settings_revision_is_a_validation_error()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        await api.Sql("""
            INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
                SELECT key,2,'null','old',now() FROM iam.settings WHERE version=1;
            INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
                SELECT key,3,value_json,'current',now() FROM iam.settings WHERE version=1;
            """);
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        await TestBrowser.Code(await admin.Write(HttpMethod.Post, "/security-settings/revisions/2/restore",
            new { version = 3, reason = "Kiểm tra phiên bản trước" }), 422, "VALIDATION_FAILED");
    }

    private static async Task<string> ResetToken(IdentityFixture api, Guid userId)
    {
        var token = Secrets.Token();
        await api.Sql("""
            INSERT INTO iam.password_reset_tokens (id,user_id,hash,expires_at)
                VALUES (uuidv7(),@user,@hash,now()+interval '10 minutes')
            """, ("user", userId), ("hash", Secrets.HashToken(token)));
        return token;
    }

    private static async Task WaitForState(IdentityFixture api, string eventType, string state, int attempts)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while ((long)(await api.Sql("""
            SELECT count(*) FROM infra.outbox WHERE event_type=@type AND state=@state AND attempts=@attempts
            """, ("type", eventType), ("state", state), ("attempts", attempts)))! == 0)
            await Task.Delay(100, timeout.Token);
    }
}
