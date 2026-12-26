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
        Assert.True(routes.Length >= 40);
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

        var routeSource = api.Factory.Services.GetRequiredService<EndpointDataSource>();
        var endpoints = routeSource.Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("api/v1/", StringComparison.Ordinal) == true &&
                        e.Metadata.GetMetadata<IAllowAnonymous>() is null).ToArray();
        Assert.True(endpoints.Length >= 35);

        foreach (var endpoint in endpoints)
        {
            var policy = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Single().Policy;
            var url = endpoint.RoutePattern.RawText!["api/v1".Length..]
                .Replace("{id}", id.ToString()).Replace("{revision}", "1");
            foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods)
            {
                var multipart = url is "/users/import" or "/profile/avatar" && method is "POST" or "PUT";
                var response = await browser.Request(new HttpMethod(method), url,
                    method == "GET" ? null : multipart ? new MultipartFormDataContent() : JsonContent.Create(new { }), csrf);
                if (!admin && policy != Access.SignedIn)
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
