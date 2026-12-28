using System.Net;
using System.Text.RegularExpressions;
using Authentication.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Pwms.Persistence.Outbox;

namespace Pwms.Integration.Tests;

public sealed class IdentityReviewMailTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task T04_inactive_invites_wait_and_email_update_invalidates_the_old_link()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var admin = api.Browser();
        using var guest = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        var role = await api.RoleId("WAREHOUSE_STAFF");
        var fresh = await admin.Write(HttpMethod.Post, "/users", new
        {
            email = "old@example.test", employeeCode = "0010", fullName = "Nhân viên",
            department = "Kho", roleIds = new[] { role }, isActive = false
        });
        Assert.Equal(HttpStatusCode.Created, fresh.StatusCode);
        var id = (await TestBrowser.Json(fresh)).GetProperty("id").GetGuid();
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM infra.outbox WHERE event_type='ACCOUNT_INVITATION'"));

        var path = $"/users/{id}";
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Post, path + "/activate",
            new { version = 1, reason = "Kiểm tra" })).StatusCode);
        var old = await api.Mail.WaitFor("old@example.test", "đã được tạo");
        var user = await TestBrowser.Json(await admin.Get(path));
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Post, path + "/deactivate",
            new { version = user.GetProperty("version").GetInt32(), reason = "Kiểm tra" })).StatusCode);
        user = await TestBrowser.Json(await admin.Get(path));
        var edit = new { version = user.GetProperty("version").GetInt32(), email = "new@example.test", employeeCode = "0010",
            fullName = "Nhân viên", department = "Kho", reason = "Đổi email" };
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Put, path, edit)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Post, path + "/activate",
            new { version = edit.version + 1, reason = "Kiểm tra" })).StatusCode);
        var renewed = await api.Mail.WaitFor("new@example.test", "đã được tạo");
        const string password = "NewExamplePassword123";
        await TestBrowser.Code(await guest.Activate(old, password), 422, "INVALID_RESET_TOKEN");
        Assert.Equal(HttpStatusCode.NoContent, (await guest.Activate(renewed, password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guest.Login("new@example.test", password)).StatusCode);
    }

    [Fact]
    public async Task T05_stale_invitation_lease_cannot_issue_a_link()
    {
        await using var api = await postgres.IsolatedApi();
        var owner = await api.SeedUser("staff", "WAREHOUSE_STAFF", activated: false);
        var jobId = Guid.NewGuid();
        var payload = $$"""{"userId":"{{owner}}","traceId":"lease-test"}""";
        await api.Sql("""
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
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.password_reset_tokens"));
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
            if (!message.Subject.Contains("đã được tạo", StringComparison.Ordinal)) return;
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
                email = "waiting@example.test", employeeCode = "NV010", fullName = "Nhân viên",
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

    [Fact]
    public async Task A_retried_account_mail_replaces_the_link_of_the_failed_attempt()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var admin = api.Browser();
        using var guest = api.Browser();
        string? lost = null;
        api.Mail.BeforeSend = (message, _) =>
        {
            if (Interlocked.CompareExchange(ref lost, message.Body, null) is null) throw new IOException("test SMTP disconnect");
            return Task.CompletedTask;
        };
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.Write(HttpMethod.Post, "/users", new
        {
            email = "retry@example.test", employeeCode = "0011", fullName = "Nhân viên", department = "Kho",
            roleIds = new[] { await api.RoleId("WAREHOUSE_STAFF") }
        })).StatusCode);
        await WaitForState(api, "PENDING", 1, "ACCOUNT_INVITATION");
        api.Clock.Advance(TimeSpan.FromMinutes(2));
        var delivered = await api.Mail.WaitFor("retry@example.test", "đã được tạo");
        const string password = "NewExamplePassword123";
        await TestBrowser.Code(await guest.Activate(lost!, password), 422, "INVALID_RESET_TOKEN");
        Assert.Equal(HttpStatusCode.NoContent, (await guest.Activate(delivered, password)).StatusCode);
    }

    private static async Task WaitForState(IdentityFixture api, string state, int attempts,
        string eventType = "PASSWORD_RESET_REQUESTED")
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while ((long)(await api.Sql("""
            SELECT count(*) FROM infra.outbox WHERE event_type=@type AND state=@state AND attempts=@attempts
            """, ("type", eventType), ("state", state), ("attempts", attempts)))! == 0)
            await Task.Delay(100, timeout.Token);
    }
}
