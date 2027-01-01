using System.Net;
using System.Net.Http.Json;

namespace Pwms.Integration.Tests;

public sealed class IdentitySessionTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Csrf_tracks_authentication_changes_and_expired_access()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("person", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        await TestBrowser.Code(await browser.Request(HttpMethod.Post, "/auth/login",
            JsonContent.Create(new { email = "person@example.test", password = TestBrowser.Password })), 400, "ANTIFORGERY_FAILED");
        var anonymous = await browser.Csrf();
        var login = await browser.Write(HttpMethod.Post, "/auth/login",
            new { email = "person@example.test", password = TestBrowser.Password }, anonymous);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var cookies = login.Headers.GetValues("Set-Cookie").ToArray();
        var access = Assert.Single(cookies, c => c.StartsWith(TestBrowser.AccessCookie + "="));
        var refresh = Assert.Single(cookies, c => c.StartsWith(TestBrowser.RefreshCookie + "="));
        Assert.Contains("path=/;", access, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", access, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", access, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", access, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", access, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/v1/auth", refresh, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", refresh, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", refresh, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", refresh, StringComparison.OrdinalIgnoreCase);

        await TestBrowser.Code(await browser.Write(HttpMethod.Put, "/profile", new { phoneNumber = "0900123467" }, anonymous),
            400, "ANTIFORGERY_FAILED");
        var signedIn = await browser.Csrf();
        api.Clock.Advance(TimeSpan.FromMinutes(4));
        var profile = await browser.Get("/profile");
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        Assert.False(profile.Headers.Contains("Set-Cookie"));
        api.Clock.Advance(TimeSpan.FromMinutes(2));
        await TestBrowser.Code(await browser.Get("/profile"), 401, "UNAUTHENTICATED");
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, "/auth/refresh", csrf: signedIn), 400, "ANTIFORGERY_FAILED");
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Post, "/auth/refresh")).StatusCode);

        var renewed = await browser.Csrf();
        api.Clock.Advance(TimeSpan.FromMinutes(16));
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, "/auth/logout", csrf: renewed), 400, "ANTIFORGERY_FAILED");
        var logout = await browser.Write(HttpMethod.Post, "/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains(logout.Headers.GetValues("Set-Cookie"), c => c.StartsWith(TestBrowser.AccessCookie + "="));
        Assert.Contains(logout.Headers.GetValues("Set-Cookie"), c => c.StartsWith(TestBrowser.RefreshCookie + "="));
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.user_sessions WHERE revocation_reason='LOGOUT'"));
    }

    [Theory]
    [InlineData(30, 60, 14, 16)]
    [InlineData(15, 60, 14, 5)]
    [InlineData(1, 10, 5, 2)]
    public async Task Working_user_keeps_the_session_after_a_pause(int idleMinutes, int stepSeconds, int workSteps, int pauseSteps)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("person", "WAREHOUSE_STAFF");
        await api.Sql("""
            INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
            SELECT key,2,jsonb_set(value_json,'{sessionIdleMinutes}',to_jsonb(@idle)),'test',now() FROM iam.settings WHERE version=1
            """, ("idle", idleMinutes));
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("person")).StatusCode);

        for (var step = 0; step < workSteps; step++)
        {
            api.Clock.Advance(TimeSpan.FromSeconds(stepSeconds));
            await LoadProfile(browser);
        }

        api.Clock.Advance(TimeSpan.FromSeconds(stepSeconds * pauseSteps));
        await LoadProfile(browser);
    }

    [Fact]
    public async Task Access_near_the_absolute_deadline_lasts_until_the_session_ends()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("person", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("person")).StatusCode);
        var deadline = api.Clock.GetUtcNow().AddMinutes(4);
        await api.Sql("UPDATE iam.user_sessions SET expires_at=@deadline", ("deadline", deadline));

        var refreshed = await browser.Write(HttpMethod.Post, "/auth/refresh");
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var access = (await TestBrowser.Json(refreshed)).GetProperty("accessExpiresAt").GetDateTimeOffset();
        Assert.Equal(deadline, access, TimeSpan.FromMilliseconds(1));
    }

    // Follows the README contract: refresh only after a 401, then retry once.
    private static async Task LoadProfile(TestBrowser browser)
    {
        if ((await browser.Get("/profile")).StatusCode == HttpStatusCode.OK) return;
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Post, "/auth/refresh")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.Get("/profile")).StatusCode);
    }

    [Fact]
    public async Task Parallel_refresh_rotates_once_then_reuse_revokes_the_session()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("person", "WAREHOUSE_STAFF");
        using var first = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await first.Login("person")).StatusCode);
        var csrf = await first.Csrf();
        using var second = api.Browser();
        second.CopyFrom(first);
        using var replay = api.Browser();
        replay.CopyFrom(first);

        var responses = await Task.WhenAll(first.Write(HttpMethod.Post, "/auth/refresh", csrf: csrf),
            second.Write(HttpMethod.Post, "/auth/refresh", csrf: csrf));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        var loser = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.False(loser.Headers.Contains("Set-Cookie"));
        await TestBrowser.Code(loser, 409, "REFRESH_ALREADY_ROTATED");

        api.Clock.Advance(TimeSpan.FromSeconds(11));
        await TestBrowser.Code(await replay.Write(HttpMethod.Post, "/auth/refresh", csrf: csrf), 401, "INVALID_REFRESH_TOKEN");
        await TestBrowser.Code(await first.Get("/profile"), 401, "UNAUTHENTICATED");
        await TestBrowser.Code(await second.Get("/profile"), 401, "UNAUTHENTICATED");
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM audit.audit_events WHERE action='REFRESH_REUSED'"));
    }

    [Fact]
    public async Task Replaying_a_grandparent_inside_grace_revokes_the_session()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("person", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        using var replay = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("person")).StatusCode);
        var csrf = await browser.Csrf();
        replay.CopyFrom(browser);

        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Post, "/auth/refresh", csrf: csrf)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Post, "/auth/refresh", csrf: csrf)).StatusCode);
        await TestBrowser.Code(await replay.Write(HttpMethod.Post, "/auth/refresh", csrf: csrf), 401, "INVALID_REFRESH_TOKEN");
        await TestBrowser.Code(await browser.Get("/profile"), 401, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task Idle_refresh_expires_and_login_keeps_old_sessions_during_temporary_lock()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("person", "WAREHOUSE_STAFF");
        using var signedIn = api.Browser();
        using var anonymous = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await signedIn.Login("person")).StatusCode);
        for (var attempt = 0; attempt < 4; attempt++)
            await TestBrowser.Code(await anonymous.Login("person", "Wrong-password12"), 401, "INVALID_CREDENTIALS");
        api.Clock.Advance(TimeSpan.FromMinutes(16));
        await TestBrowser.Code(await anonymous.Login("person", "Wrong-password12"), 401, "INVALID_CREDENTIALS");
        Assert.Equal(1, await api.Sql("SELECT access_failed_count FROM iam.users WHERE email='person@example.test'"));
        for (var attempt = 0; attempt < 3; attempt++)
            await TestBrowser.Code(await anonymous.Login("person", "Wrong-password12"), 401, "INVALID_CREDENTIALS");
        await TestBrowser.Code(await anonymous.Login("person", "Wrong-password12"), 423, "ACCOUNT_LOCKED");
        Assert.NotNull(await api.Sql("SELECT lockout_end FROM iam.users WHERE email='person@example.test'"));
        Assert.Equal(HttpStatusCode.OK, (await signedIn.Write(HttpMethod.Post, "/auth/refresh")).StatusCode);

        api.Clock.Advance(TimeSpan.FromMinutes(31));
        await TestBrowser.Code(await signedIn.Write(HttpMethod.Post, "/auth/refresh"), 401, "INVALID_REFRESH_TOKEN");
        var throttled = await anonymous.Login("missing");
        await TestBrowser.Code(throttled, 429, "TOO_MANY_REQUESTS");
        Assert.True(throttled.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task Changing_password_keeps_current_session_and_checks_password_history()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("person", "WAREHOUSE_STAFF");
        using var current = api.Browser();
        using var other = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await current.Login("person")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.Login("person")).StatusCode);

        const string replacement = "Warehouse-Access-2027";
        var update = new { currentPassword = TestBrowser.Password, newPassword = replacement, confirmPassword = replacement };
        Assert.Equal(HttpStatusCode.NoContent, (await current.Write(HttpMethod.Put, "/profile/password", update)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await current.Get("/profile")).StatusCode);
        await TestBrowser.Code(await other.Get("/profile"), 401, "UNAUTHENTICATED");

        var reuse = new { currentPassword = replacement, newPassword = TestBrowser.Password, confirmPassword = TestBrowser.Password };
        await TestBrowser.Code(await current.Write(HttpMethod.Put, "/profile/password", reuse), 422, "PASSWORD_REUSED");
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.password_history"));
    }

    [Fact]
    public async Task Password_change_failures_only_revoke_the_current_session()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("person", "WAREHOUSE_STAFF");
        using var first = api.Browser();
        using var second = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await first.Login("person")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await second.Login("person")).StatusCode);
        var request = new { currentPassword = "Wrong-password12", newPassword = "Updated-Pass451", confirmPassword = "Updated-Pass451" };
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var failed = await first.Write(HttpMethod.Put, "/profile/password", request);
            await TestBrowser.Code(failed, 422, "INVALID_CURRENT_PASSWORD");
            Assert.True((await TestBrowser.Json(failed)).GetProperty("errors").TryGetProperty("currentPassword", out _));
        }
        await TestBrowser.Code(await first.Get("/profile"), 401, "UNAUTHENTICATED");
        Assert.Equal(HttpStatusCode.OK, (await second.Get("/profile")).StatusCode);
        using var third = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await third.Login("person")).StatusCode);
    }
}
