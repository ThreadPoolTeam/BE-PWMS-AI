using System.Net;
using System.Text.RegularExpressions;

namespace Pwms.Integration.Tests;

public sealed class IdentityReviewHighTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task C02_email_verification_keeps_only_the_proven_session()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF", confirmed: false, mustChange: true);
        using var proven = api.Browser();
        using var other = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await proven.Login("staff")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.Login("staff")).StatusCode);
        var mail = await api.Mail.WaitFor("staff@example.test", "Mã xác thực email");
        var otp = Regex.Match(mail, @"\b[0-9]{6}\b").Value;
        Assert.Equal(HttpStatusCode.NoContent,
            (await proven.Write(HttpMethod.Post, "/auth/email-verification/confirm", new { otp })).StatusCode);
        await TestBrowser.Code(await other.Get("/profile"), 401, "UNAUTHENTICATED");
        await TestBrowser.Code(await other.Write(HttpMethod.Post, "/auth/refresh"), 401, "INVALID_REFRESH_TOKEN");

        const string freshPassword = "Fresh-Warehouse-72";
        var change = new { currentPassword = TestBrowser.Password, newPassword = freshPassword, confirmPassword = freshPassword };
        Assert.Equal(HttpStatusCode.OK, (await other.Login("staff")).StatusCode);
        var reentered = await TestBrowser.Json(await other.Get("/profile"));
        Assert.False(reentered.GetProperty("emailConfirmed").GetBoolean());
        await TestBrowser.Code(await other.Write(HttpMethod.Put, "/profile/password", change), 403, "EMAIL_VERIFICATION_REQUIRED");
        Assert.Equal(HttpStatusCode.NoContent, (await proven.Write(HttpMethod.Put, "/profile/password", change)).StatusCode);
    }

    [Fact]
    public async Task C03_own_password_change_invalidates_an_outstanding_reset_otp()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        using var anonymous = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("staff")).StatusCode);
        const string email = "staff@example.test";
        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.Write(HttpMethod.Post, "/auth/forgot-password", new { email })).StatusCode);
        var otp = Regex.Match(await api.Mail.WaitFor(email, "Mã đặt lại"), @"\b[0-9]{6}\b").Value;
        const string freshPassword = "Fresh-Warehouse-72";
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Write(HttpMethod.Put, "/profile/password",
            new { currentPassword = TestBrowser.Password, newPassword = freshPassword, confirmPassword = freshPassword })).StatusCode);
        await TestBrowser.Code(await anonymous.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp }),
            422, "OTP_INVALID_OR_EXPIRED");
        Assert.Equal(HttpStatusCode.OK, (await browser.Get("/profile")).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task C04_expired_access_logout_revokes_the_session_in_either_rotation_order(bool refreshFirst)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var refreshed = api.Browser();
        using var loggedOut = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await refreshed.Login("staff")).StatusCode);
        await refreshed.Csrf();
        loggedOut.CopyFrom(refreshed);
        api.Clock.Advance(TimeSpan.FromMinutes(16));
        if (refreshFirst)
            Assert.Equal(HttpStatusCode.OK, (await refreshed.Write(HttpMethod.Post, "/auth/refresh")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await loggedOut.Write(HttpMethod.Post, "/auth/logout")).StatusCode);
        await TestBrowser.Code(await refreshed.Get("/profile"), 401, "UNAUTHENTICATED");
        await TestBrowser.Code(await refreshed.Write(HttpMethod.Post, "/auth/refresh"), 401, "INVALID_REFRESH_TOKEN");
    }

    [Fact]
    public async Task C05_incomplete_administrator_cannot_replace_the_last_usable_administrator()
    {
        await using var api = await postgres.IsolatedApi();
        var original = await api.SeedUser("first-admin", "SYSTEM_ADMIN");
        var invited = await api.SeedUser("invited-admin", "SYSTEM_ADMIN", confirmed: false, mustChange: true);
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("first-admin")).StatusCode);
        var staff = await api.RoleId("WAREHOUSE_STAFF");
        var change = new { version = 1, roleIds = new[] { staff } };
        var path = $"/users/{original}/roles";

        await TestBrowser.Code(await browser.Write(HttpMethod.Put, path, change), 409, "LAST_ADMIN");
        await api.Sql("UPDATE iam.users SET email_confirmed=true WHERE id=@id", ("id", invited));
        await TestBrowser.Code(await browser.Write(HttpMethod.Put, path, change), 409, "LAST_ADMIN");
        await api.Sql("UPDATE iam.users SET must_change_password=false WHERE id=@id", ("id", invited));
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Put, path, change)).StatusCode);
    }
}
