namespace Pwms.Integration.Tests.Contract;

public sealed class RateLimitContract(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Login_rate_limit_is_per_address_and_includes_retry_after()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var client = env.Browser();
        for (var index = 0; index < 10; index++)
        {
            using var failed = await client.Login("missing" + index);
            await ContractAssert.Problem(failed, 401, "INVALID_CREDENTIALS", []);
        }
        using var limited = await client.Login("missing");
        await ContractAssert.Problem(limited, 429, "TOO_MANY_REQUESTS", []);
        ContractAssert.RetryAfter(limited);
        using var other = env.Browser();
        using var allowed = await other.Login("contractstaff");
        await ContractAssert.Success(allowed, 200);
    }

    [Theory]
    [InlineData("/auth/forgot-password/verify-otp", "OTP_INVALID_OR_EXPIRED")]
    [InlineData("/auth/email-verification/confirm", "OTP_INVALID_OR_EXPIRED")]
    [InlineData("/auth/reset-password", "INVALID_RESET_TOKEN")]
    public async Task Verification_and_reset_enforce_an_IP_budget(string path, string firstCode)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        var route = ContractRoutes.Find("POST", path);
        await env.Identity.SeedUser("otpbudget", "WAREHOUSE_STAFF", confirmed: false);
        using var browser = route.NeedsAccount ? await env.Login("otpbudget") : env.Browser();
        var otp = route.NeedsAccount ? "12345" : ContractAssert.MailCode;
        const string ip = "192.0.2.17";
        using var limitedClient = route.NeedsAccount ? await env.Login("otpbudget", ip) : env.Browser(ip);
        var body = env.Json(route);
        if (route.NeedsAccount) body["otp"] = otp;
        for (var count = 0; count < 65; count++)
        {
            using var response = await env.Send(limitedClient, route, body: body);
            if ((int)response.StatusCode == 429)
            {
                Assert.True(count > 0);
                await ContractAssert.Problem(response, 429, "TOO_MANY_REQUESTS", [], otp);
                ContractAssert.RetryAfter(response);
                using var allowed = await env.Send(browser, route, body: body);
                await ContractAssert.Problem(allowed, 422, firstCode, route.NeedsAccount ? ["otp"] : [], otp);
                return;
            }
            await ContractAssert.Problem(response, 422, firstCode, route.NeedsAccount ? ["otp"] : [], otp);
        }
        Assert.Fail("The API accepted 65 attempts within one rate-limit window.");
    }

    [Fact]
    public async Task Import_enforces_a_user_budget_on_preview_requests()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = await env.Login();
        var route = ContractRoutes.Find("POST", "/users/import");
        for (var count = 0; count < 30; count++)
        {
            using var response = await env.Send(browser, route);
            if ((int)response.StatusCode == 429)
            {
                Assert.True(count > 0);
                await ContractAssert.Problem(response, 429, "TOO_MANY_REQUESTS", []);
                ContractAssert.RetryAfter(response);
                Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.users WHERE email LIKE 'imported%'"));
                return;
            }
            await ContractAssert.Success(response, 200);
        }
        Assert.Fail("The API accepted 30 previews within one rate-limit window.");
    }
}
