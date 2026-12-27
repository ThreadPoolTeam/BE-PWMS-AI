using System.Net;
using System.Text.RegularExpressions;
using Authentication.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Pwms.Persistence.Outbox;

namespace Pwms.Integration.Tests;

public sealed class IdentityReviewMailTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task T04_inactive_invites_wait_and_email_update_invalidates_the_old_password()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var admin = api.Browser();
        using var guest = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        var role = await api.RoleId("WAREHOUSE_STAFF");
        var fresh = await admin.Write(HttpMethod.Post, "/users", new
        {
            userName = "invite", email = "old@example.test", employeeCode = "0010", fullName = "Nhân viên",
            department = "Kho", roleIds = new[] { role }, isActive = false
        });
        Assert.Equal(HttpStatusCode.Created, fresh.StatusCode);
        var id = (await TestBrowser.Json(fresh)).GetProperty("id").GetGuid();
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM infra.outbox WHERE event_type='ACCOUNT_INVITATION'"));

        var path = $"/users/{id}";
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Post, path + "/activate",
            new { version = 1, reason = "Kiểm tra" })).StatusCode);
        var old = Temporary(await api.Mail.WaitFor("old@example.test", "Thông tin đăng nhập"));
        var user = await TestBrowser.Json(await admin.Get(path));
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Post, path + "/deactivate",
            new { version = user.GetProperty("version").GetInt32(), reason = "Kiểm tra" })).StatusCode);
        user = await TestBrowser.Json(await admin.Get(path));
        var edit = new { version = user.GetProperty("version").GetInt32(), email = "new@example.test", employeeCode = "0010",
            fullName = "Nhân viên", department = "Kho" };
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Put, path, edit)).StatusCode);
        Assert.Equal(true, await api.Sql("SELECT password_hash = '' FROM iam.users WHERE id=@id", ("id", id)));
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Post, path + "/activate",
            new { version = edit.version + 1, reason = "Kiểm tra" })).StatusCode);
        var renewed = Temporary(await api.Mail.WaitFor("new@example.test", "Thông tin đăng nhập"));
        await TestBrowser.Code(await guest.Login("invite", old), 401, "INVALID_CREDENTIALS");
        Assert.Equal(HttpStatusCode.OK, (await guest.Login("invite", renewed)).StatusCode);
    }

    [Fact]
    public async Task T05_stale_invitation_lease_cannot_change_the_password()
    {
        await using var api = await postgres.IsolatedApi();
        var owner = await api.SeedUser("staff", "WAREHOUSE_STAFF");
        var jobId = Guid.NewGuid();
        var payload = $$"""{"userId":"{{owner}}","traceId":"lease-test"}""";
        await api.Sql("""
            UPDATE iam.users SET activated_at=null,password_hash='',must_change_password=true WHERE id=@owner;
            INSERT INTO iam.account_invitations (user_id,delivery_id,status,attempts,queued_at)
                VALUES (@owner,@job,'PENDING',0,now());
            INSERT INTO infra.outbox (event_id,destination,event_type,state,payload,attempts,next_attempt_at,lease_until,created_at)
                VALUES (@job,'MAIL','ACCOUNT_INVITATION','LEASED',@payload::jsonb,2,now(),now()+interval '2 minutes',now());
            """, ("owner", owner), ("job", jobId), ("payload", payload));

        await using var scope = api.Factory.Services.CreateAsyncScope();
        var delivery = scope.ServiceProvider.GetRequiredService<IdentityMailDelivery>();
        var stale = new OutboxMessage
        {
            EventId = jobId, Destination = OutboxDestination.Mail, EventType = "ACCOUNT_INVITATION",
            Payload = payload, Attempts = 1, State = OutboxState.Leased
        };
        Assert.Null(await delivery.Prepare(stale, CancellationToken.None));
        Assert.Equal(true, await api.Sql("SELECT password_hash = '' FROM iam.users WHERE id=@id", ("id", owner)));
    }

    [Fact]
    public async Task T06_a_failed_fifth_otp_delivery_can_retry_without_issuing_a_sixth_code()
    {
        await using var api = await postgres.IsolatedApi();
        var owner = await api.SeedUser("staff", "WAREHOUSE_STAFF");
        await api.Sql("""
            INSERT INTO iam.email_otps (id,user_id,purpose,protected_code,created_at,expires_at,failed_attempts,invalidated_at)
              SELECT uuidv7(),@user,'RESET_PASSWORD','unused',now()-interval '8 minutes',
                  now()+interval '2 minutes',0,now() FROM generate_series(1,4)
            """, ("user", owner));
        string? firstBody = null;
        api.Mail.BeforeSend = (message, _) =>
        {
            if (Interlocked.CompareExchange(ref firstBody, message.Body, null) is null)
                throw new IOException("test SMTP disconnect");
            return Task.CompletedTask;
        };
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Write(HttpMethod.Post, "/auth/forgot-password",
            new { email = "staff@example.test" })).StatusCode);
        await WaitForState(api, "PENDING", 1);
        api.Clock.Advance(TimeSpan.FromMinutes(2));
        await WaitForState(api, "SENT", 2);
        Assert.Equal(1, api.Mail.Count("Mã đặt lại"));
        var retried = await api.Mail.WaitFor("staff@example.test", "Mã đặt lại");
        Assert.Equal(Regex.Match(firstBody!, @"\b[0-9]{6}\b").Value, Regex.Match(retried, @"\b[0-9]{6}\b").Value);
        Assert.Equal(5L, await api.Sql("SELECT count(*) FROM iam.email_otps WHERE purpose='RESET_PASSWORD'"));
    }

    [Fact]
    public async Task T07_otp_delivery_does_not_wait_for_an_invitation_send()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Mail.BeforeSend = async (message, ct) =>
        {
            if (!message.Subject.Contains("Thông tin đăng nhập", StringComparison.Ordinal)) return;
            started.TrySetResult();
            await release.Task.WaitAsync(ct);
        };
        using var admin = api.Browser();
        using var anonymous = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        var role = await api.RoleId("WAREHOUSE_STAFF");
        try
        {
            Assert.Equal(HttpStatusCode.Created, (await admin.Write(HttpMethod.Post, "/users", new
            {
                userName = "waiting", email = "waiting@example.test", employeeCode = "NV010", fullName = "Nhân viên",
                department = "Kho", roleIds = new[] { role }
            })).StatusCode);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.NoContent, (await anonymous.Write(HttpMethod.Post, "/auth/forgot-password",
                new { email = "admin@example.test" })).StatusCode);
            await api.Mail.WaitFor("admin@example.test", "Mã đặt lại", timeout: TimeSpan.FromSeconds(8));
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task T14_otp_with_an_unavailable_protection_key_is_an_invalid_code()
    {
        await using var api = await postgres.IsolatedApi();
        var owner = await api.SeedUser("staff", "WAREHOUSE_STAFF");
        await api.Sql("""
            INSERT INTO iam.email_otps (id,user_id,purpose,protected_code,created_at,expires_at,failed_attempts)
            VALUES (uuidv7(),@user,'RESET_PASSWORD','old-inaccessible-key',now(),now()+interval '10 minute',0)
            """, ("user", owner));
        using var browser = api.Browser();
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp",
            new { email = "staff@example.test", otp = "123456" }), 422, "OTP_INVALID_OR_EXPIRED");
        Assert.Equal(true, await api.Sql("SELECT invalidated_at IS NOT NULL FROM iam.email_otps WHERE user_id=@id", ("id", owner)));
    }

    private static string Temporary(string body) => Regex.Match(body, @"Mật khẩu tạm: ([A-Za-z0-9]+)").Groups[1].Value;

    private static async Task WaitForState(IdentityFixture api, string state, int attempts)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while ((long)(await api.Sql("""
            SELECT count(*) FROM infra.outbox WHERE event_type='PASSWORD_RESET_REQUESTED' AND state=@state AND attempts=@attempts
            """, ("state", state), ("attempts", attempts)))! == 0)
            await Task.Delay(100, timeout.Token);
    }
}
