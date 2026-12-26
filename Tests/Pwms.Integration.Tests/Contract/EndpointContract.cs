using Xunit.Abstractions;

namespace Pwms.Integration.Tests.Contract;

public abstract partial class EndpointContract(PostgresFixture postgres, ITestOutputHelper output)
{
    private readonly List<string> _failures = [];
    private int _passed;

    protected async Task Errors(string method, string path)
    {
        var route = ContractRoutes.Find(method, path);
        await using var env = await ContractEnvironment.Start(postgres);
        if (route.Writes)
        {
            using var csrfBrowser = env.Browser();
            await Case("missing CSRF header", async () =>
            {
                using var response = await env.Send(csrfBrowser, route, withCsrf: false);
                await ContractAssert.Problem(response, 400, "ANTIFORGERY_FAILED", []);
            });
        }
        if (route.NeedsAccount || route.Access == AccessLevel.Cookie)
        {
            using var anonymous = env.Browser();
            await Case(route.Path == "/auth/logout" ? "logout without session cookies" : "anonymous", async () =>
            {
                using var response = await env.Send(anonymous, route);
                if (route.Path == "/auth/logout")
                {
                    await ContractAssert.Success(response, 204);
                    Assert.Empty(anonymous.Cookie(TestBrowser.AccessCookie));
                    Assert.Empty(anonymous.Cookie(TestBrowser.RefreshCookie));
                }
                else
                {
                    await ContractAssert.Problem(response, 401,
                        route.Path == "/auth/refresh" ? "INVALID_REFRESH_TOKEN" : "UNAUTHENTICATED", []);
                }
            });
        }
        if (route.NeedsPermission)
        {
            foreach (var role in new[] { "OPERATIONS_STAFF", "WAREHOUSE_STAFF", "AUTHORIZED_MANAGER" })
            {
                await env.Identity.SeedUser(role, role);
                using var staff = await env.Login(role);
                await Case($"missing permission ({role})", async () =>
                {
                    using var response = await env.Send(staff, route);
                    await ContractAssert.Problem(response, 403, "FORBIDDEN", []);
                });
            }
        }
        if (route.Setup is not (SetupAccess.Email or SetupAccess.Both))
            await SetupDenied(env, route, confirmed: false, "EMAIL_VERIFICATION_REQUIRED");
        if (route.Setup is not (SetupAccess.Password or SetupAccess.Both))
            await SetupDenied(env, route, confirmed: true, "PASSWORD_CHANGE_REQUIRED");

        var isEmailOtp = path.StartsWith("/auth/email-verification/");
        if (isEmailOtp)
            await env.Identity.SeedUser("pending", "WAREHOUSE_STAFF", confirmed: false, mustChange: true);
        using var authorized = await env.Login(isEmailOtp ? "pending" : "contractadmin");
        await RouteCases(env, route, authorized);
        await QueryCases(env, route, authorized);
        if (route.Body == BodyKind.Json) await JsonRequests(env, route, isEmailOtp);
        if (route.Body == BodyKind.File) await FileRequests(env, route);
        Finish();
    }

    protected async Task Success(string method, string path)
    {
        var route = ContractRoutes.Find(method, path);
        await using var env = await ContractEnvironment.Start(postgres);
        using var admin = await env.Login();
        await Case("success and persisted state", () => SuccessCases.Run(env, route, admin));
        Finish();
    }

    private async Task SetupDenied(ContractEnvironment env, ContractRoute route, bool confirmed, string code)
    {
        var user = confirmed ? "needs-password" : "needs-email";
        using var browser = await env.LoginDuringAccountSetup(user, confirmed);
        await Case(code, async () =>
        {
            using var response = await env.Send(browser, route);
            await ContractAssert.Problem(response, 403, code, []);
        });
    }

    private async Task RouteCases(ContractEnvironment env, ContractRoute route, TestBrowser browser)
    {
        var revision = route.Path.Contains("{revision}", StringComparison.Ordinal);
        if (!revision && !route.Path.Contains("{id}", StringComparison.Ordinal)) return;
        await Case("malformed route parameter", async () =>
        {
            using var response = await env.Send(browser, route, env.Path(route, "bad-value"));
            await ContractAssert.Problem(response, 400, "BAD_REQUEST", [revision ? "revision" : "id"]);
        });
        await Case("nonexistent route resource", async () =>
        {
            using var response = await env.Send(browser, route, env.Path(route, revision ? "9000" : Guid.NewGuid().ToString()));
            await ContractAssert.Problem(response, 404, "NOT_FOUND", []);
        });
    }

    private async Task QueryCases(ContractEnvironment env, ContractRoute route, TestBrowser browser)
    {
        foreach (var item in Contract.QueryCases.For(route))
            await Case($"query {item.Query}", async () =>
            {
                using var response = await env.Send(browser, route, env.Path(route) + "?" + item.Query);
                if (item.Status == 200 && route.Path.EndsWith("/export", StringComparison.Ordinal))
                {
                    Assert.Equal(200, (int)response.StatusCode);
                    Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
                }
                else if (item.Status == 200)
                {
                    var json = await ContractAssert.Success(response, 200);
                    if (item.Query == "page=1&pageSize=1") ContractAssert.Page(json, 1, 1);
                    if (item.Query == "page=2&pageSize=200") ContractAssert.Page(json, 2, 200);
                    if (item.Query.StartsWith("day=", StringComparison.Ordinal))
                        Assert.Equal(item.Query[4..], json.GetProperty("day").GetString());
                }
                else await ContractAssert.Problem(response, item.Status, item.Code, item.Fields);
            });
    }

    private async Task FileRequests(ContractEnvironment env, ContractRoute route)
    {
        using var browser = await env.Login();
        const int limit = 2 * 1024 * 1024;
        var fileName = route.Path == "/users/import" ? "huge.xlsx" : "huge.png";
        var mediaType = route.Path == "/users/import" ? ContractEnvironment.Spreadsheet : "image/png";
        var cases = new (string Label, Func<HttpContent> Content, int Status, string Code, string[] Fields)[]
        {
            ("missing file", () => new MultipartFormDataContent { new StringContent("other field") }, 422, "VALIDATION_FAILED", ["file"]),
            ("empty file", () => ContractEnvironment.Upload([], "empty.png", "image/png"), 422, "VALIDATION_FAILED", ["file"]),
            ("wrong form field", () => ContractEnvironment.Upload([1], "test.png", "image/png", "other"), 422, "VALIDATION_FAILED", ["file"]),
            ("wrong content type", () => new StringContent("invalid"), 415, "UNSUPPORTED_MEDIA_TYPE", []),
            ("file over limit", () => ContractEnvironment.Upload(new byte[limit + 1], fileName, mediaType), 413, "PAYLOAD_TOO_LARGE", []),
            ("request over old server limit", () => ContractEnvironment.Upload(new byte[limit + 32_768], fileName, mediaType), 413, "PAYLOAD_TOO_LARGE", [])
        };
        foreach (var item in cases)
            await Case(item.Label, async () =>
            {
                using var response = await browser.Request(new HttpMethod(route.Method), env.Path(route),
                    item.Content(), await browser.Csrf());
                await ContractAssert.Problem(response, item.Status, item.Code, item.Fields);
            });
    }

    private async Task Case(string name, Func<Task> run)
    {
        try
        {
            await run();
            _passed++;
            output.WriteLine($"PASS {name}");
        }
        catch (Exception exception)
        {
            _failures.Add($"{name}: {exception.Message}");
            output.WriteLine($"FAIL {name}");
        }
    }

    private void Finish()
    {
        output.WriteLine($"Contract cases: {_passed} passed, {_failures.Count} failed");
        Assert.True(_failures.Count == 0, string.Join(Environment.NewLine, _failures));
    }
}
