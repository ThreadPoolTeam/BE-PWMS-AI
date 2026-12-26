using System.Net;

using System.Text;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Pwms.Integration.Tests;

public sealed class IdentityApiContractRegressionTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData("/profile/sessions")]
    [InlineData("/security-settings/revisions")]
    public async Task List_paging_uses_the_public_query_parameters(string route)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var browser = api.Browser();
        using var other = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.Login("admin")).StatusCode);
        await api.Sql("""
            INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
                SELECT key,2,value_json,'test',now() FROM iam.settings WHERE version=1
            """);

        var page = await browser.Get(route + "?page=2&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var result = await TestBrowser.Json(page);
        Assert.Equal(2, result.GetProperty("page").GetInt32());
        Assert.Equal(1, result.GetProperty("pageSize").GetInt32());
        Assert.Single(result.GetProperty("items").EnumerateArray());
        await TestBrowser.Code(await browser.Get(route + "?page=NaN"), 400, "BAD_REQUEST");
        await TestBrowser.Code(await browser.Get(route + "?page=0"), 422, "VALIDATION_FAILED");
    }

    [Theory]
    [InlineData("{", "body")]
    [InlineData("{\"version\":1,\"phoneNumber\":{\"wrongType\":true}}", "phoneNumber")]
    public async Task Json_binding_errors_only_include_the_public_fields(string content, string field)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("staff")).StatusCode);
        var response = await browser.Request(HttpMethod.Put, "/profile",
            new StringContent(content, Encoding.UTF8, "application/json"), await browser.Csrf());
        await TestBrowser.Code(response, 400, "BAD_REQUEST");
        var errors = (await TestBrowser.Json(response)).GetProperty("errors");
        Assert.Equal(field, Assert.Single(errors.EnumerateObject()).Name);
    }

    [Fact]
    public async Task Validation_uses_camel_case_for_each_nested_field_segment()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        var result = await browser.Write(HttpMethod.Put, "/security-settings", new
        {
            version = 1, reason = "Kiểm tra trường dữ liệu",
            value = new
            {
                passwordMinLength = 9, passwordHistoryCount = 3, failedLoginLimit = 5,
                failedLoginWindowMinutes = 15, lockoutMinutes = 15, sessionIdleMinutes = 30, sessionMaxHours = 12
            }
        });
        await TestBrowser.Code(result, 422, "VALIDATION_FAILED");
        Assert.Equal("value.passwordMinLength", Assert.Single((await TestBrowser.Json(result))
            .GetProperty("errors").EnumerateObject()).Name);
    }

    [Fact]
    public async Task Accept_header_rejects_unknown_json_formats_and_allows_browser_file_downloads()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);

        var rejected = await browser.Request(HttpMethod.Get, "/profile", accept: "text/plain");
        await TestBrowser.Code(rejected, 406, "NOT_ACCEPTABLE");
        Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
        foreach (var media in new[] { null, "*/*", "application/json", "application/problem+json" })
        {
            var successful = await browser.Request(HttpMethod.Get, "/profile", accept: media);
            Assert.Equal(HttpStatusCode.OK, successful.StatusCode);
            Assert.Equal("application/json", successful.Content.Headers.ContentType?.MediaType);
        }

        const string browserNavigation = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
        Assert.Equal(HttpStatusCode.OK, (await browser.Request(HttpMethod.Get, "/users/import-template", accept: browserNavigation)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.Request(HttpMethod.Get, "/audit-events/export", accept: browserNavigation)).StatusCode);
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([0xff, 0xd8, 0xff, 0x1]), "file", "avatar.jpg");
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Request(HttpMethod.Put, "/profile/avatar", form, await browser.Csrf())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.Request(HttpMethod.Get, "/profile/avatar",
            accept: "image/avif,image/webp,image/*,*/*;q=0.8")).StatusCode);
    }

    [Fact]
    public async Task Repeated_logout_without_session_cookies_clears_both_cookies_and_documents_204()
    {
        await using var api = await postgres.IsolatedApi();
        using var browser = api.Browser();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var logout = await browser.Write(HttpMethod.Post, "/auth/logout");
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
            var cookies = logout.Headers.GetValues("Set-Cookie").ToArray();
            Assert.Contains(cookies, c => c.StartsWith(TestBrowser.AccessCookie + "=;", StringComparison.Ordinal));
            Assert.Contains(cookies, c => c.StartsWith(TestBrowser.RefreshCookie + "=;", StringComparison.Ordinal));
        }

        var endpoint = api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "api/v1/auth/logout");
        Assert.Contains("204", endpoint.Metadata.GetMetadata<IEndpointDescriptionMetadata>()?.Description);
    }
}
