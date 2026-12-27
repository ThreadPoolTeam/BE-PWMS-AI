namespace Pwms.Integration.Tests.Contract;

public sealed class AuthStateContract(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Hourly_email_OTP_limit_has_retry_after_and_keeps_the_fifth_code_valid()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        var api = env.Identity;
        var user = await api.SeedUser("hourly", "WAREHOUSE_STAFF", confirmed: false);
        using var browser = await env.Login("hourly");
        const string subject = "Mã xác thực email";
        const string email = "hourly@example.test";
        var otp = ContractAssert.ExtractOtp(await api.Mail.WaitFor(email, subject));
        for (var occurrence = 2; occurrence <= 5; occurrence++)
        {
            api.Clock.Advance(TimeSpan.FromMinutes(2));
            using var renewed = await browser.Write(HttpMethod.Post, "/auth/refresh");
            await ContractAssert.Success(renewed, 200);
            using var sent = await browser.Write(HttpMethod.Post, "/auth/email-verification/send");
            await ContractAssert.Success(sent, 204);
            otp = ContractAssert.ExtractOtp(await api.Mail.WaitFor(email, subject, occurrence));
        }
        api.Clock.Advance(TimeSpan.FromMinutes(2));
        using var limited = await browser.Write(HttpMethod.Post, "/auth/email-verification/send");
        await ContractAssert.Problem(limited, 429, "TOO_MANY_REQUESTS", [], otp);
        ContractAssert.RetryAfter(limited);
        Assert.Equal(5L, await api.Sql("SELECT count(*) FROM iam.email_otps WHERE user_id=@id", ("id", user)));
        using var confirm = await browser.Write(HttpMethod.Post, "/auth/email-verification/confirm", new { otp });
        await ContractAssert.Success(confirm, 204);
    }

    [Theory]
    [InlineData("/auth/forgot-password")]
    [InlineData("/auth/forgot-password/verify-otp")]
    [InlineData("/auth/reset-password")]
    public async Task Recovery_allows_an_unverified_account_cookie(string path)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = await env.LoginUnverified("setup");
        using var anon = env.Browser();
        const string email = "contractstaff@example.test";
        var route = ContractRoutes.Find("POST", path);
        var body = env.Json(route);
        if (path.EndsWith("/verify-otp"))
        {
            using var requested = await anon.Write(HttpMethod.Post, "/auth/forgot-password", new { email });
            await ContractAssert.Success(requested, 204);
            body["otp"] = ContractAssert.ExtractOtp(await env.Identity.Mail.WaitFor(email, "Mã đặt lại"));
        }
        if (path.EndsWith("/reset-password")) body["resetToken"] = await EndpointContract.ValidResetToken(env);
        using var response = await env.Send(browser, route, body: body);
        await ContractAssert.Success(response, route.Status);
    }

    [Fact]
    public async Task Confirming_email_revokes_other_pending_sessions()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        await env.Identity.SeedUser("sessionproof", "WAREHOUSE_STAFF", confirmed: false);
        using var owner = await env.Login("sessionproof");
        using var other = await env.Login("sessionproof");
        var otp = ContractAssert.ExtractOtp(await env.Identity.Mail.WaitFor("sessionproof@example.test", "Mã xác thực email"));
        using var verify = await owner.Write(HttpMethod.Post, "/auth/email-verification/confirm", new { otp });
        await ContractAssert.Success(verify, 204);
        using var oldProfile = await other.Get("/profile");
        await ContractAssert.Problem(oldProfile, 401, "UNAUTHENTICATED", [], otp);
        var oldRefresh = other.Cookie(TestBrowser.RefreshCookie);
        using var oldRotation = await other.Write(HttpMethod.Post, "/auth/refresh");
        await ContractAssert.Problem(oldRotation, 401, "INVALID_REFRESH_TOKEN", [], oldRefresh);
        using var relogin = env.Browser();
        using var reopened = await relogin.Login("sessionproof");
        Assert.True((await ContractAssert.Success(reopened, 200)).GetProperty("emailConfirmed").GetBoolean());
        using var ownerChange = await env.Send(owner, ContractRoutes.Find("PUT", "/profile/password"));
        await ContractAssert.Success(ownerChange, 204);
    }

    [Fact]
    public async Task Logout_using_the_direct_parent_cookie_revokes_the_rotated_session()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var current = await env.Login("contractstaff");
        using var parent = env.Browser();
        parent.Cookie(TestBrowser.RefreshCookie, current.Cookie(TestBrowser.RefreshCookie), "/api/v1/auth");
        using var rotation = await current.Write(HttpMethod.Post, "/auth/refresh");
        await ContractAssert.Success(rotation, 200);
        using var logout = await parent.Write(HttpMethod.Post, "/auth/logout");
        await ContractAssert.Success(logout, 204);
        using var check = await current.Get("/profile");
        await ContractAssert.Problem(check, 401, "UNAUTHENTICATED", [], current.Cookie(TestBrowser.AccessCookie));
        Assert.Equal(1L, await env.Identity.Sql("SELECT count(*) FROM iam.user_sessions WHERE user_id=@id AND revoked_at IS NOT NULL", ("id", env.UserId)));
    }

    [Fact]
    public async Task Changing_password_invalidates_a_previous_recovery_OTP()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = await env.Login("contractstaff");
        using var anonymous = env.Browser();
        const string email = "contractstaff@example.test";
        using var request = await anonymous.Write(HttpMethod.Post, "/auth/forgot-password", new { email });
        await ContractAssert.Success(request, 204);
        var otp = ContractAssert.ExtractOtp(await env.Identity.Mail.WaitFor(email, "Mã đặt lại"));
        using var change = await env.Send(browser, ContractRoutes.Find("PUT", "/profile/password"));
        await ContractAssert.Success(change, 204);
        using var verify = await anonymous.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp });
        await ContractAssert.Problem(verify, 422, "OTP_INVALID_OR_EXPIRED", [], otp);
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.email_otps WHERE user_id=@id AND invalidated_at IS NULL", ("id", env.UserId)));
    }

    [Fact]
    public async Task Recovery_trims_the_email_OTP_and_reset_token()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var anon = env.Browser();
        const string email = " contractstaff@example.test ";
        using var request = await anon.Write(HttpMethod.Post, "/auth/forgot-password", new { email });
        await ContractAssert.Success(request, 204);
        var otp = ContractAssert.ExtractOtp(await env.Identity.Mail.WaitFor(email.Trim(), "Mã đặt lại"));
        using var verify = await anon.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp = " " + otp + " " });
        var resetToken = (await ContractAssert.Success(verify, 200)).GetProperty("resetToken").GetString();
        using var reset = await anon.Write(HttpMethod.Post, "/auth/reset-password", new
        {
            resetToken = " " + resetToken + " ", newPassword = ContractAssert.NewPassword, confirmPassword = ContractAssert.NewPassword
        });
        await ContractAssert.Success(reset, 204);
    }
}
