using System.Net;
using System.Text.RegularExpressions;

namespace Pwms.Integration.Tests;

public sealed class IdentityEmailChangeTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string NewEmail = "moved@example.test";

    [Fact]
    public async Task Changed_email_cannot_reset_the_password_until_the_owner_verifies_it()
    {
        await using var api = await postgres.IsolatedApi();
        var id = await Prepare(api);
        using var admin = api.Browser();
        using var guest = api.Browser();
        using var owner = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ChangeEmail(admin, id)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await guest.Write(HttpMethod.Post, "/auth/forgot-password", new { email = NewEmail })).StatusCode);
        await WaitForState(api, "PASSWORD_RESET_REQUESTED", "SKIPPED");
        Assert.Equal(0, api.Mail.Count("Mã đặt lại"));
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.email_otps WHERE purpose='RESET_PASSWORD'"));

        Assert.Equal(HttpStatusCode.OK, (await owner.Login(NewEmail)).StatusCode);
        var otp = Regex.Match(await api.Mail.WaitFor(NewEmail, "Mã xác thực email"), @"\b\d{6}\b").Value;
        Assert.Equal(HttpStatusCode.NoContent,
            (await owner.Write(HttpMethod.Post, "/auth/email-verification/confirm", new { otp })).StatusCode);

        api.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.NoContent,
            (await guest.Write(HttpMethod.Post, "/auth/forgot-password", new { email = NewEmail })).StatusCode);
        await api.Mail.WaitFor(NewEmail, "Mã đặt lại");
    }

    [Fact]
    public async Task Code_issued_before_the_email_lost_its_verification_is_refused()
    {
        await using var api = await postgres.IsolatedApi();
        var id = await Prepare(api);
        using var guest = api.Browser();
        const string email = "staff@example.test";
        Assert.Equal(HttpStatusCode.NoContent,
            (await guest.Write(HttpMethod.Post, "/auth/forgot-password", new { email })).StatusCode);
        var otp = Regex.Match(await api.Mail.WaitFor(email, "Mã đặt lại"), @"\b\d{6}\b").Value;
        await api.Sql("UPDATE iam.users SET email_confirmed=false WHERE id=@id", ("id", id));

        await TestBrowser.Code(await guest.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp }),
            422, "OTP_INVALID_OR_EXPIRED");
    }

    [Fact]
    public async Task Previous_verified_email_is_told_once_and_is_not_kept_in_the_outbox()
    {
        await using var api = await postgres.IsolatedApi();
        var id = await Prepare(api);
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ChangeEmail(admin, id)).StatusCode);
        var body = await api.Mail.WaitFor("staff@example.test", "đã bị thay đổi");
        Assert.DoesNotContain(NewEmail, body);
        await WaitForState(api, "EMAIL_CHANGED", "SENT");

        // The address above was never verified, so a second change tells nobody.
        Assert.Equal(HttpStatusCode.OK, (await ChangeEmail(admin, id, 2, "third@example.test")).StatusCode);
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM infra.outbox WHERE event_type='EMAIL_CHANGED'"));

        api.Clock.Advance(TimeSpan.FromHours(2));
        using var restarted = api.Factory.WithWebHostBuilder(_ => { }).CreateClient();
        await WaitFor(api, "SELECT count(*) FROM infra.outbox WHERE event_type='EMAIL_CHANGED' AND NOT payload ? 'email'");
    }

    [Fact]
    public async Task Changing_an_email_needs_a_reason_and_the_audit_keeps_it()
    {
        await using var api = await postgres.IsolatedApi();
        var id = await Prepare(api);
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        foreach (var reason in new[] { null, "   " })
        {
            var refused = await ChangeEmail(admin, id, reason: reason);
            await TestBrowser.Code(refused, 422, "VALIDATION_FAILED");
            Assert.True((await TestBrowser.Json(refused)).GetProperty("errors").TryGetProperty("reason", out _));
        }
        Assert.Equal("staff@example.test", await api.Sql("SELECT email FROM iam.users WHERE id=@id", ("id", id)));

        Assert.Equal(HttpStatusCode.OK, (await ChangeEmail(admin, id, email: "STAFF@example.test", reason: null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ChangeEmail(admin, id, 2)).StatusCode);
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM audit.audit_events WHERE action='USER_UPDATED' AND reason='Đổi hộp thư'"));
    }

    private static async Task<Guid> Prepare(IdentityFixture api)
    {
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        return await api.SeedUser("staff", "WAREHOUSE_STAFF");
    }

    private static Task<HttpResponseMessage> ChangeEmail(TestBrowser admin, Guid id, int version = 1,
        string email = NewEmail, string? reason = "Đổi hộp thư") =>
        admin.Write(HttpMethod.Put, $"/users/{id}", new
        {
            version, email, employeeCode = "staff", fullName = "staff", department = "Kho", reason
        });

    private static Task WaitForState(IdentityFixture api, string eventType, string state) =>
        WaitFor(api, $"SELECT count(*) FROM infra.outbox WHERE event_type='{eventType}' AND state='{state}'");

    private static async Task WaitFor(IdentityFixture api, string countSql)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while ((long)(await api.Sql(countSql))! == 0)
            await Task.Delay(100, timeout.Token);
    }
}
