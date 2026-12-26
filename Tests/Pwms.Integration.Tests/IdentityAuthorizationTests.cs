using System.Net;
using System.Net.Http.Json;
using Authentication.Application;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Pwms.Integration.Tests;

public sealed class IdentityAuthorizationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Every_route_has_intentional_authentication_and_each_write_body_has_a_validator()
    {
        await using var api = await postgres.IsolatedApi();
        var routes = api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("api/v1/", StringComparison.Ordinal) == true).ToArray();
        var declared = routes.SelectMany(route => route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods
            .Select(method => new KeyValuePair<(string, string), string>((method, "/" + route.RoutePattern.RawText),
                route.Metadata.GetMetadata<IAllowAnonymous>() is not null ? IdentityEndpointPolicyMatrix.Anonymous
                    : route.Metadata.GetOrderedMetadata<IAuthorizeData>().Single().Policy!))).ToDictionary();
        Assert.Equal(IdentityEndpointPolicyMatrix.Expected.OrderBy(x => x.Key), declared.OrderBy(x => x.Key));
        using var scope = api.Factory.Services.CreateScope();
        foreach (var route in routes)
        {
            var publicEndpoint = route.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var policies = route.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.True(publicEndpoint || policies.Count > 0 && policies.All(p => !string.IsNullOrEmpty(p.Policy)),
                route.RoutePattern.RawText);
            if (route.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.All(HttpMethodsSafe) == true) continue;
            var action = route.Metadata.GetMetadata<ControllerActionDescriptor>();
            Assert.NotNull(action);
            foreach (var parameter in action.Parameters.Where(p =>
                         p.BindingInfo?.BindingSource?.Id is nameof(BindingSource.Body) or nameof(BindingSource.Form)))
                Assert.NotEmpty(scope.ServiceProvider.GetServices(typeof(IValidator<>).MakeGenericType(parameter.ParameterType)));
        }
    }

    [Theory]
    [InlineData("SYSTEM_ADMIN", true)]
    [InlineData("OPERATIONS_STAFF", false)]
    [InlineData("WAREHOUSE_STAFF", false)]
    [InlineData("AUTHORIZED_MANAGER", false)]
    public async Task Role_by_endpoint_matrix(string role, bool admin)
    {
        await using var api = await postgres.IsolatedApi();
        var id = await api.SeedUser("matrix", role);
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("matrix")).StatusCode);
        var csrf = await browser.Csrf();

        foreach (var entry in IdentityEndpointPolicyMatrix.Expected.Where(e => e.Value != IdentityEndpointPolicyMatrix.Anonymous))
        {
            var method = entry.Key.Method;
            var url = entry.Key.Route["/api/v1".Length..].Replace("{id}", id.ToString()).Replace("{revision}", "1");
            var multipart = url is "/users/import" or "/profile/avatar" && method is "POST" or "PUT";
            var response = await browser.Request(new HttpMethod(method), url,
                method is "GET" or "DELETE" ? null : multipart ? new MultipartFormDataContent() : JsonContent.Create(new { }), csrf);
            if (!admin && entry.Value != Access.SignedIn)
            {
                Assert.True(response.StatusCode == HttpStatusCode.Forbidden,
                    $"{role} {method} {url}: {(int)response.StatusCode}");
            }
            else
            {
                Assert.True((int)response.StatusCode is >= 200 and < 500 &&
                            response.StatusCode is not HttpStatusCode.Unauthorized and not HttpStatusCode.Forbidden,
                    $"{role} {method} {url}: {(int)response.StatusCode}");
            }
        }
    }

    [Theory]
    [InlineData("USER_MANAGE", "/users")]
    [InlineData("ROLE_MANAGE", "/permissions")]
    [InlineData("CONFIG_MANAGE", "/security-settings")]
    [InlineData("AUDIT_VIEW", "/audit-events")]
    public async Task L06_single_permission_grants_only_its_administration_group(string code, string allowed)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "OPERATIONS_STAFF");
        await api.Sql("""
            INSERT INTO iam.role_permissions SELECT r.id,p.id FROM iam.roles r CROSS JOIN iam.permissions p
            WHERE r.code='OPERATIONS_STAFF' AND p.code=@permission
            """, ("permission", code));
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("staff")).StatusCode);
        foreach (var path in new[] { "/users", "/permissions", "/security-settings", "/audit-events" })
            Assert.Equal(path == allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await browser.Get(path)).StatusCode);
    }

    [Fact]
    public async Task Protocol_errors_are_problem_details_and_do_not_echo_input()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        var csrf = await browser.Csrf();

        await TestBrowser.Code(await browser.Request(HttpMethod.Patch, "/profile"), 405, "METHOD_NOT_ALLOWED");
        await TestBrowser.Code(await browser.Get("/users/not-a-guid"), 400, "BAD_REQUEST");
        await TestBrowser.Code(await browser.Get("/users?page=not-a-number"), 400, "BAD_REQUEST");
        await TestBrowser.Code(await browser.Request(HttpMethod.Put, "/profile", csrf: csrf), 400, "BAD_REQUEST");
        await TestBrowser.Code(await browser.Request(HttpMethod.Put, "/profile",
            new StringContent("{bad json containing a secret", System.Text.Encoding.UTF8, "application/json"), csrf),
            400, "BAD_REQUEST");
        await TestBrowser.Code(await browser.Request(HttpMethod.Put, "/profile",
            new StringContent("untrusted", System.Text.Encoding.UTF8, "text/plain"), csrf), 415, "UNSUPPORTED_MEDIA_TYPE");
        await TestBrowser.Code(await browser.Request(HttpMethod.Put, "/profile",
            JsonContent.Create(new { phoneNumber = new { wrong = true } }), csrf), 400, "BAD_REQUEST");

        using var file = new MultipartFormDataContent();
        file.Add(new ByteArrayContent(new byte[2 * 1024 * 1024 + 1]), "File", "too-large.png");
        await TestBrowser.Code(await browser.Request(HttpMethod.Put, "/profile/avatar", file, csrf), 413, "PAYLOAD_TOO_LARGE");
    }

    private static bool HttpMethodsSafe(string method) => method is "GET" or "HEAD" or "OPTIONS";
}
