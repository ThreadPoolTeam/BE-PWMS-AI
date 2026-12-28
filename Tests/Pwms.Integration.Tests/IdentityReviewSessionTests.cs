using System.Net;
using System.Net.Http.Json;

namespace Pwms.Integration.Tests;

public sealed class IdentityReviewSessionTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task T01_logout_after_csrf_clears_both_cookies_when_the_transaction_fails()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        await api.Sql("""
            CREATE FUNCTION audit.reject_logout() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.action = 'LOGOUT' THEN RAISE EXCEPTION 'test logout unavailable'; END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER reject_logout BEFORE INSERT ON audit.audit_events
                FOR EACH ROW EXECUTE FUNCTION audit.reject_logout();
            """);
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("staff")).StatusCode);
        var noCsrf = await browser.Request(HttpMethod.Post, "/auth/logout");
        await TestBrowser.Code(noCsrf, 400, "ANTIFORGERY_FAILED");
        Assert.False(noCsrf.Headers.Contains("Set-Cookie"));

        var logout = await browser.Write(HttpMethod.Post, "/auth/logout");
        await TestBrowser.Code(logout, 500, "INTERNAL_ERROR");
        Assert.Contains(logout.Headers.GetValues("Set-Cookie"), value =>
            value.StartsWith(TestBrowser.AccessCookie + "=;", StringComparison.Ordinal) &&
            value.Contains("path=/;", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(logout.Headers.GetValues("Set-Cookie"), value =>
            value.StartsWith(TestBrowser.RefreshCookie + "=;", StringComparison.Ordinal) &&
            value.Contains("path=/api/v1/auth", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.user_sessions WHERE revoked_at IS NULL"));
    }

    [Fact]
    public async Task T02_old_access_cookie_respects_the_latest_refresh_idle_deadline()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var live = api.Browser();
        using var stale = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await live.Login("staff")).StatusCode);
        stale.CopyFrom(live);
        api.Clock.Advance(TimeSpan.FromMinutes(2));
        await api.Sql("""
            INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
            SELECT key,2,jsonb_set(value_json,'{sessionIdleMinutes}','1'),'test',now() FROM iam.settings WHERE version=1
            """);
        Assert.Equal(HttpStatusCode.OK, (await live.Write(HttpMethod.Post, "/auth/refresh")).StatusCode);
        api.Clock.Advance(TimeSpan.FromMinutes(2));
        await TestBrowser.Code(await stale.Get("/profile"), 401, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task T03_valid_form_token_without_header_and_malformed_multipart_are_rejected_as_csrf()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("staff")).StatusCode);
        var csrf = await browser.Csrf();
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(csrf), "__RequestVerificationToken");
        form.Add(new ByteArrayContent([0xff, 0xd8, 0xff]), "file", "avatar.jpg");
        await TestBrowser.Code(await browser.Request(HttpMethod.Put, "/profile/avatar", form), 400, "ANTIFORGERY_FAILED");
        using var invalid = new StringContent("multipart without boundary", System.Text.Encoding.UTF8, "multipart/form-data");
        await TestBrowser.Code(await browser.Request(HttpMethod.Put, "/profile/avatar", invalid), 400, "ANTIFORGERY_FAILED");
    }

    [Fact]
    public async Task T10_profile_rejects_a_stale_version_after_an_administrator_update()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        var staff = await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var admin = api.Browser();
        using var owner = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.Login("staff")).StatusCode);
        var original = (await TestBrowser.Json(await owner.Get("/profile"))).GetProperty("version").GetInt32();

        var update = new { version = original, email = "staff@example.test", employeeCode = "staff",
            fullName = "staff", department = "Kho", phoneNumber = "0909991002" };
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Put, $"/users/{staff}", update)).StatusCode);
        await TestBrowser.Code(await owner.Write(HttpMethod.Put, "/profile", new { version = original, phoneNumber = "0909991003" }),
            409, "VERSION_CONFLICT");
        var latest = (await TestBrowser.Json(await owner.Get("/profile"))).GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await owner.Write(HttpMethod.Put, "/profile", new { version = latest, phoneNumber = "0909991004" })).StatusCode);
        await TestBrowser.Code(await admin.Write(HttpMethod.Put, $"/users/{staff}", update with { version = latest }),
            409, "VERSION_CONFLICT");
    }
}
