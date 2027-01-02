using Authentication.Application;
using Pwms.Integration.Tests.Contract;

namespace Pwms.Integration.Tests;

public sealed class IdentityTurnstileTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private Task<ContractEnvironment> Start() => ContractEnvironment.Start(postgres, new SignInProtection(TwoStep: false, TurnstileSecret: "secret"));

    [Fact]
    public async Task Login_and_forgot_password_need_a_token_that_Cloudflare_accepts()
    {
        await using var env = await Start();
        using var browser = env.Browser();
        await ContractAssert.Problem(await Login(browser, null), 422, "TURNSTILE_FAILED", []);
        await ContractAssert.Problem(await Login(browser, "bad-token"), 422, "TURNSTILE_FAILED", []);
        Assert.Equal(0, await env.Identity.Sql("SELECT access_failed_count FROM iam.users WHERE id=@id", ("id", env.UserId)));
        await ContractAssert.Success(await Login(browser, TurnstileStub.GoodToken), 200);

        await ContractAssert.Problem(await browser.Write(HttpMethod.Post, "/auth/forgot-password",
            new { email = "contractstaff@example.test" }), 422, "TURNSTILE_FAILED", []);
        await ContractAssert.Success(await browser.Write(HttpMethod.Post, "/auth/forgot-password",
            new { email = "contractstaff@example.test", turnstileToken = TurnstileStub.GoodToken }), 204);
    }

    [Fact]
    public async Task Outage_skips_the_check_after_three_failures_and_recovery_restores_it()
    {
        await using var env = await Start();
        var stub = env.Identity.Turnstile;
        stub.IsDown = true;
        using var browser = env.Browser();
        await ContractAssert.Problem(await Login(browser, null), 503, "SERVICE_UNAVAILABLE", []);
        await ContractAssert.Problem(await Login(browser, null), 503, "SERVICE_UNAVAILABLE", []);
        await ContractAssert.Success(await Login(browser, null), 200);
        Assert.Contains("Không kết nối được", await env.Identity.Mail.WaitFor("contractadmin@example.test", "Turnstile"));

        // While down only one login per minute tries Cloudflare again.
        await ContractAssert.Success(await Login(browser, null), 200);
        Assert.Equal(3, stub.Calls);

        stub.IsDown = false;
        env.Identity.Clock.Advance(TimeSpan.FromSeconds(61));
        await ContractAssert.Problem(await Login(browser, null), 422, "TURNSTILE_FAILED", []);
        await ContractAssert.Success(await Login(browser, TurnstileStub.GoodToken), 200);
    }

    [Fact]
    public async Task Outage_uses_the_lower_address_limit()
    {
        await using var env = await Start();
        await env.SetPolicy(new { ipFailedLoginLimit = 50, ipFailedLoginLimitWithoutTurnstile = 2, skipTurnstile = true });
        using var browser = env.Browser();
        await ContractAssert.Problem(await browser.Login("one"), 401, "INVALID_CREDENTIALS", []);
        await ContractAssert.Problem(await browser.Login("two"), 401, "INVALID_CREDENTIALS", []);
        await ContractAssert.Problem(await browser.Login("contractstaff"), 429, "TOO_MANY_FAILURES", []);
        Assert.Equal(0, env.Identity.Turnstile.Calls);
    }

    private static Task<HttpResponseMessage> Login(TestBrowser browser, string? token) => browser.Write(HttpMethod.Post, "/auth/login",
        new { email = "contractstaff@example.test", password = TestBrowser.Password, turnstileToken = token });
}
