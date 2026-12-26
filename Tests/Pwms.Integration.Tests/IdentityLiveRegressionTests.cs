using System.Net;

namespace Pwms.Integration.Tests;

public sealed class IdentityLiveRegressionTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Profile_password_validation_reports_all_fields_without_leaking_the_inputs()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        await api.Sql("""
            INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
            SELECT key,2,jsonb_set(value_json,'{passwordMinLength}','20'),'test',now()
            FROM iam.settings WHERE key='security' AND version=1
            """);
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("staff")).StatusCode);
        const string tooShort = "MotMatKhau17";
        const string mismatch = "Confidential-Confirm-49";
        var response = await browser.Write(HttpMethod.Put, "/profile/password",
            new { currentPassword = TestBrowser.Password, newPassword = tooShort, confirmPassword = mismatch });
        await AssertPasswordErrors(response, 20, tooShort, mismatch);

        const string valid = "Warehouse-Password-2027";
        response = await browser.Write(HttpMethod.Put, "/profile/password",
            new { currentPassword = TestBrowser.Password, newPassword = valid, confirmPassword = mismatch });
        await TestBrowser.Code(response, 422, "VALIDATION_FAILED");
        var issues = (await TestBrowser.Json(response)).GetProperty("errors");
        Assert.Equal("Mật khẩu xác nhận không khớp", issues.GetProperty("confirmPassword")[0].GetString());
        Assert.DoesNotContain(valid, issues.GetRawText());
        Assert.DoesNotContain(mismatch, issues.GetRawText());
    }

    [Fact]
    public async Task User_creation_reports_every_conflicting_identifier()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        await api.SeedUser("first", "WAREHOUSE_STAFF");
        await api.SeedUser("second", "WAREHOUSE_STAFF");
        await api.SeedUser("third", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        var role = await api.RoleId("WAREHOUSE_STAFF");
        var response = await browser.Write(HttpMethod.Post, "/users", new
        {
            userName = " FIRST ", email = " SECOND@EXAMPLE.TEST ", employeeCode = " THIRD ",
            fullName = "Nhân viên", department = "Kho", roleIds = new[] { role }
        });
        await TestBrowser.Code(response, 409, "DUPLICATE_VALUE");
        var errors = (await TestBrowser.Json(response)).GetProperty("errors").EnumerateObject();
        Assert.Equal(new[] { "email", "employeeCode", "userName" }, errors.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(4L, await api.Sql("SELECT count(*) FROM iam.users"));
    }

    [Fact]
    public async Task Administrator_reset_issues_a_sixteen_character_temporary_password()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        var staff = await api.SeedUser("staff", "WAREHOUSE_STAFF");
        await api.Sql("""
            INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
            SELECT key,2,jsonb_set(value_json,'{passwordMinLength}','20'),'test',now()
            FROM iam.settings WHERE key='security' AND version=1
            """);
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        var response = await admin.Write(HttpMethod.Post, $"/users/{staff}/reset-password", new { version = 1, reason = "Xác minh danh tính" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var dto = await TestBrowser.Json(response);
        var password = dto.GetProperty("temporaryPassword").GetString()!;
        AssertTemporaryPassword(password);
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("staff", password)).StatusCode);
    }

    [Fact]
    public async Task Email_verification_resend_returns_429_and_retry_after_during_cooldown()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("person", "WAREHOUSE_STAFF", confirmed: false, mustChange: true);
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("person")).StatusCode);
        const string email = "person@example.test";
        await api.Mail.WaitFor(email, "Mã xác thực email");

        api.Clock.Advance(TimeSpan.FromSeconds(20));
        var rejected = await browser.Write(HttpMethod.Post, "/auth/email-verification/send");
        await TestBrowser.Code(rejected, 429, "TOO_MANY_REQUESTS");
        Assert.InRange(rejected.Headers.RetryAfter?.Delta?.TotalSeconds ?? 0, 1, 40);
        Assert.Equal(1, api.Mail.Count("Mã xác thực email"));

        api.Clock.Advance(TimeSpan.FromSeconds(41));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Write(HttpMethod.Post, "/auth/email-verification/send")).StatusCode);
        await api.Mail.WaitFor(email, "Mã xác thực email", 2);
        Assert.Equal(2, api.Mail.Count("Mã xác thực email"));
    }

    internal static async Task AssertPasswordErrors(HttpResponseMessage response, int minimum, params string[] secrets)
    {
        await TestBrowser.Code(response, 422, "PASSWORD_POLICY");
        var errors = (await TestBrowser.Json(response)).GetProperty("errors");
        var policy = errors.GetProperty("newPassword")[0].GetString()!;
        Assert.Contains($"từ {minimum} đến 128 ký tự", policy);
        Assert.Contains("có chữ cái và chữ số", policy);
        Assert.Equal("Mật khẩu xác nhận không khớp", errors.GetProperty("confirmPassword")[0].GetString());
        var body = await response.Content.ReadAsStringAsync();
        foreach (var secret in secrets) Assert.DoesNotContain(secret, body);
    }

    internal static void AssertTemporaryPassword(string password)
    {
        Assert.Equal(16, password.Length);
        var hasRequiredClasses = password.Any(char.IsAsciiLetterUpper) && password.Any(char.IsAsciiLetterLower) &&
            password.Any(char.IsAsciiDigit);
        Assert.True(hasRequiredClasses);
        Assert.True(password.All(c => char.IsAsciiLetterOrDigit(c) && !"0O1lI".Contains(c)));
    }
}
