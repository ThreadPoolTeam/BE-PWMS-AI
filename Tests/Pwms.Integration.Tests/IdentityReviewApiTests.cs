using System.Net;
using Authentication.Application;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Pwms.Integration.Tests;

public sealed class IdentityReviewApiTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task BUG_01_import_requires_user_manage_and_hides_other_owners_records()
    {
        await using var api = await postgres.IsolatedApi();
        var owner = await api.SeedUser("admin", "SYSTEM_ADMIN");
        await api.SeedUser("reader", "OPERATIONS_STAFF");
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        var import = Guid.NewGuid();
        await api.Sql("""
            INSERT INTO iam.role_permissions
                SELECT r.id,p.id FROM iam.roles r CROSS JOIN iam.permissions p
                WHERE r.code='OPERATIONS_STAFF' AND p.code='USER_MANAGE';
            INSERT INTO iam.user_imports (id,created_by,total,created_at) VALUES (@id,@owner,1,now());
            """, ("id", import), ("owner", owner));
        using var admin = api.Browser();
        using var reader = api.Browser();
        using var staff = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.Login("reader")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.Login("staff")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.Get($"/users/imports/{import}")).StatusCode);
        await TestBrowser.Code(await reader.Get($"/users/imports/{import}"), 404, "NOT_FOUND");
        await TestBrowser.Code(await reader.Get($"/users/imports/{Guid.NewGuid()}"), 404, "NOT_FOUND");
        await TestBrowser.Code(await staff.Get($"/users/imports/{import}"), 403, "FORBIDDEN");
    }

    [Fact]
    public async Task BUG_02_email_verification_hourly_limit_returns_retry_after()
    {
        await using var api = await postgres.IsolatedApi();
        var user = await api.SeedUser("staff", "WAREHOUSE_STAFF", confirmed: false, mustChange: true);
        await api.Sql("""
            INSERT INTO iam.email_otps (id,user_id,purpose,protected_code,created_at,expires_at,failed_attempts,invalidated_at)
            SELECT uuidv7(),@user,'VERIFY_EMAIL','unused',now()-interval '20 minutes',
                now()-interval '10 minutes',0,now() FROM generate_series(1,5)
            """, ("user", user));
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("staff")).StatusCode);
        var response = await browser.Write(HttpMethod.Post, "/auth/email-verification/send");
        await TestBrowser.Code(response, 429, "TOO_MANY_REQUESTS");
        Assert.InRange(response.Headers.RetryAfter?.Delta?.TotalMinutes ?? 0, 38, 41);
    }

    [Theory]
    [InlineData("api/v1/profile/avatar", "/profile/avatar", "PUT", "avatar.png")]
    [InlineData("api/v1/users/import", "/users/import", "POST", "users.xlsx")]
    public async Task BUG_03_server_allows_upload_to_reach_the_readable_application_limit(string route, string path,
        string method, string fileName)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        var endpoint = api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == route && e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains(method));
        Assert.Equal(10 * 1024 * 1024L, endpoint.Metadata.GetMetadata<IRequestSizeLimitMetadata>()!.MaxRequestBodySize);
        using var multipart = new MultipartFormDataContent();
        multipart.Add(new ByteArrayContent(new byte[3 * 1024 * 1024]), "file", fileName);
        await TestBrowser.Code(await browser.Request(new HttpMethod(method), path, multipart, await browser.Csrf()),
            413, "PAYLOAD_TOO_LARGE");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NOTE_02_incomplete_accounts_can_use_the_public_reset_flow(bool confirmed)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF", confirmed: confirmed, mustChange: true);
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("staff")).StatusCode);
        const string email = "staff@example.test";
        Assert.Equal(HttpStatusCode.NoContent,
            (await browser.Write(HttpMethod.Post, "/auth/forgot-password", new { email })).StatusCode);
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp",
            new { email, otp = "000001" }), 422, "OTP_INVALID_OR_EXPIRED");
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, "/auth/reset-password",
            new { resetToken = new string('a', 64), newPassword = "Changed-Pass123", confirmPassword = "Changed-Pass123" }),
            422, "INVALID_RESET_TOKEN");
    }
}
