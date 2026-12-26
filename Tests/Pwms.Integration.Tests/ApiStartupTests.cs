using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Pwms.Integration.Tests;

public sealed class ApiStartupTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _factory = new();

    public void Dispose() => _factory.Dispose();

    // Port 1 is never PostgreSQL, so these tests do not depend on a database.
    private HttpClient CreateClient(string environment) => _factory.WithWebHostBuilder(host => host
        .UseEnvironment(environment)
        .UseSetting("ConnectionStrings:pwms", "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2")
        .ConfigureAppConfiguration((_, config) => IdentityFixture.ConfigureTest(config, "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2")))
        .CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/openapi/v1.json")]
    [InlineData("/scalar/")]
    public async Task Development_serves_health_and_api_docs(string path)
    {
        var response = await CreateClient("Development").GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/scalar/")]
    public async Task Production_hides_api_docs(string path)
    {
        var response = await CreateClient("Production").GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task OpenApi_explains_that_logout_works_without_session_cookies()
    {
        using var client = CreateClient("Development");
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var action = document.GetProperty("paths").GetProperty("/api/v1/auth/logout").GetProperty("post");
        Assert.Contains("thiếu cả hai cookie", action.GetProperty("description").GetString());
        Assert.True(action.GetProperty("responses").TryGetProperty("204", out _));
    }

    [Fact]
    public async Task Ready_fails_when_database_is_unreachable()
    {
        var response = await CreateClient("Development").GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_route_returns_problem_with_code_and_trace_id()
    {
        var response = await CreateClient("Development").GetAsync("/missing");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("traceId").GetString()));
    }
}
