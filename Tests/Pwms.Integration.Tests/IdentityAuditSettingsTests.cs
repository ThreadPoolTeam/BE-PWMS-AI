using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;

namespace Pwms.Integration.Tests;

public sealed class IdentityAuditSettingsTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Security_settings_validate_ranges_append_revisions_and_reject_stale_versions()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        var version = (await TestBrowser.Json(await browser.Get("/security-settings"))).GetProperty("version").GetInt32();
        object Policy(int min) => new
        {
            passwordMinLength = min, passwordHistoryCount = 3, failedLoginLimit = 5,
            failedLoginWindowMinutes = 15, lockoutMinutes = 15, sessionIdleMinutes = 30, sessionMaxHours = 12
        };
        var invalid = new { version, value = Policy(9), reason = "Kiểm thử" };
        await TestBrowser.Code(await browser.Write(HttpMethod.Put, "/security-settings", invalid), 422, "VALIDATION_FAILED");
        var update = new { version, value = Policy(12), reason = "Tăng độ dài mật khẩu" };
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Put, "/security-settings", update)).StatusCode);
        using var anonymous = api.Browser();
        var policy = await TestBrowser.Json(await anonymous.Get("/auth/password-policy"));
        Assert.Equal(12, policy.GetProperty("minLength").GetInt32());
        await TestBrowser.Code(await browser.Write(HttpMethod.Put, "/security-settings", update), 409, "VERSION_CONFLICT");
        var restored = await browser.Write(HttpMethod.Post, "/security-settings/revisions/1/restore",
            new { version = 2, reason = "Khôi phục cấu hình" });
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        var view = await TestBrowser.Json(restored);
        Assert.Equal(3, view.GetProperty("version").GetInt32());
        Assert.Equal(10, view.GetProperty("value").GetProperty("passwordMinLength").GetInt32());
        Assert.Equal(3L, await api.Sql("SELECT count(*) FROM iam.settings"));
        Assert.Equal(2L, await api.Sql("SELECT count(*) FROM audit.audit_events WHERE target_type='SECURITY_SETTINGS'"));
    }

    [Fact]
    public async Task Settings_left_out_of_an_update_keep_their_current_values()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        async Task<HttpResponseMessage> Put(int version, string added)
        {
            var value = JsonNode.Parse($$"""
                {"passwordMinLength":10,"passwordHistoryCount":3,"failedLoginLimit":5,"failedLoginWindowMinutes":15,"lockoutMinutes":15,"sessionIdleMinutes":30,"sessionMaxHours":12{{added}}}
                """);
            return await browser.Write(HttpMethod.Put, "/security-settings", new { version, value, reason = "Kiểm thử" });
        }
        Assert.Equal(HttpStatusCode.OK, (await Put(1, ""","ipFailedLoginLimit":40,"alertGroupingMinutes":60,"skipTurnstile":true""")).StatusCode);

        var view = (await TestBrowser.Json(await Put(2, ""))).GetProperty("value");
        Assert.Equal(40, view.GetProperty("ipFailedLoginLimit").GetInt32());
        Assert.Equal(60, view.GetProperty("alertGroupingMinutes").GetInt32());
        Assert.True(view.GetProperty("skipTurnstile").GetBoolean());

        // Fits the default limit of 100, but not the stored one of 40.
        await TestBrowser.Code(await Put(3, ""","ipFailedLoginLimitWithoutTurnstile":50"""), 422, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Audit_export_sanitizes_formulas_limits_rows_and_logs_the_export()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        await api.Sql("""
            INSERT INTO audit.audit_events (id,occurred_at,actor_name,action,target_type,succeeded,reason,trace_id)
            VALUES (uuidv7(),now(),'  =SUM(1,2)','CHECKED','USER',true,'+1','export-test')
            """);
        var exported = await browser.Get("/audit-events/export");
        Assert.Equal(HttpStatusCode.OK, exported.StatusCode);
        Assert.Equal("text/csv", exported.Content.Headers.ContentType!.MediaType);
        var csv = await exported.Content.ReadAsStringAsync();
        Assert.Contains("'  =SUM(1,2)", csv);
        Assert.Contains("'+1", csv);
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM audit.audit_events WHERE action='AUDIT_EXPORTED'"));
        var summary = await browser.Get("/audit-events/summary");
        Assert.Equal(HttpStatusCode.OK, summary.StatusCode);
        Assert.Equal(1, (await TestBrowser.Json(summary)).GetProperty("usersLoggedIn").GetInt32());

        await api.Sql("""
            INSERT INTO audit.audit_events (id,occurred_at,action,target_type,succeeded,trace_id)
            SELECT uuidv7(),now(),'CHECKED','USER',true,'export-test' FROM generate_series(1, 10001)
            """);
        await TestBrowser.Code(await browser.Get("/audit-events/export"), 422, "AUDIT_EXPORT_LIMIT");
        await TestBrowser.Code(await browser.Get("/audit-events?from=2020-01-01T00:00:00Z"), 422, "AUDIT_DATE_RANGE");
    }

    [Fact]
    public async Task Trusted_proxy_sets_the_external_scheme_but_untrusted_proxy_cannot_set_request_ip()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var factory = api.Factory.WithWebHostBuilder(host =>
        {
            host.UseSetting("Security:TrustedProxies:0", "127.0.0.1");
            host.UseSetting("https_port", "443");
        });
        var proxied = await factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Loopback;
            context.Request.Scheme = "http";
            context.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 5173);
            context.Request.Path = "/api/v1/auth/antiforgery";
            context.Request.Headers["X-Forwarded-Proto"] = "https";
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.6";
        });
        Assert.Equal(200, proxied.Response.StatusCode);
        Assert.Contains(proxied.Response.Headers.SetCookie, c => c!.StartsWith("__Host-pwms-csrf=", StringComparison.Ordinal) &&
            c.Contains("secure", StringComparison.OrdinalIgnoreCase));

        var untrusted = await factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.7");
            context.Request.Scheme = "http";
            context.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 5173);
            context.Request.Path = "/api/v1/auth/antiforgery";
            context.Request.Headers["X-Forwarded-Proto"] = "https";
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.6";
        });
        Assert.Equal(307, untrusted.Response.StatusCode);
        Assert.Equal(0, untrusted.Response.Headers.SetCookie.Count);
    }
}
