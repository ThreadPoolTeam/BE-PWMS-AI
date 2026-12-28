namespace Pwms.Integration.Tests.Contract;

public sealed class SecurityTransitionsContract(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData("deactivate")]
    [InlineData("revoke-sessions")]
    [InlineData("update-email")]
    public async Task Admin_mutations_invalidate_existing_recovery_tokens(string action)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var admin = await env.Login();
        using var staff = await env.Login("contractstaff");
        var resetToken = await EndpointContract.ValidResetToken(env);
        var id = ("id", (object)env.UserId);
        var method = action == "update-email" ? "PUT" : "POST";
        var path = action == "update-email" ? "/users/{id}" : $"/users/{{id}}/{action}";
        var route = ContractRoutes.Find(method, path);
        var body = env.Json(route);
        if (action == "update-email")
        {
            body["email"] = "new-email@example.test";
            body["reason"] = "Đổi hộp thư";
        }
        using var mutation = await env.Send(admin, route, body: body);
        await ContractAssert.Success(mutation, route.Status);
        using var invalid = await staff.Get("/profile");
        await ContractAssert.Problem(invalid, 401, "UNAUTHENTICATED", [], staff.Cookie(TestBrowser.AccessCookie));
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.password_reset_tokens WHERE user_id=@id AND invalidated_at IS NULL", id));

        using var anonymous = env.Browser();
        using var reset = await anonymous.Write(HttpMethod.Post, "/auth/reset-password", new
        {
            resetToken, newPassword = ContractAssert.NewPassword, confirmPassword = ContractAssert.NewPassword
        });
        await ContractAssert.Problem(reset, 422, "INVALID_RESET_TOKEN", [], resetToken);
    }

    [Fact]
    public async Task Expired_reset_token_cannot_change_the_password()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        var resetToken = await EndpointContract.ValidResetToken(env);
        env.Identity.Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        using var anonymous = env.Browser();
        using var reset = await anonymous.Write(HttpMethod.Post, "/auth/reset-password", new
        {
            resetToken, newPassword = ContractAssert.NewPassword, confirmPassword = ContractAssert.NewPassword
        });
        await ContractAssert.Problem(reset, 422, "INVALID_RESET_TOKEN", [], resetToken);
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.password_history WHERE user_id=@id", ("id", env.UserId)));
    }

    [Fact]
    public async Task Unreadable_OTP_is_reported_like_an_incorrect_OTP()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = env.Browser();
        const string email = "contractstaff@example.test";
        using var forgot = await browser.Write(HttpMethod.Post, "/auth/forgot-password", new { email });
        await ContractAssert.Success(forgot, 204);
        var otp = ContractAssert.ExtractOtp(await env.Identity.Mail.WaitFor(email, "Mã đặt lại"));
        await env.Identity.Sql("UPDATE iam.email_otps SET protected_code='unreadable-test-data' WHERE user_id=@id", ("id", env.UserId));
        using var response = await browser.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp });
        await ContractAssert.Problem(response, 422, "OTP_INVALID_OR_EXPIRED", [], otp);
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.password_reset_tokens"));
    }

    [Theory]
    [InlineData("/profile/password")]
    [InlineData("/auth/reset-password")]
    public async Task Password_policy_and_confirmation_report_both_fields_without_echoing_input(string path)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = path.StartsWith("/auth/") ? env.Browser() : await env.Login();
        var route = ContractRoutes.Find(path.StartsWith("/auth/") ? "POST" : "PUT", path);
        var body = env.Json(route);
        const string shortPassword = "Dai7!";
        const string confirmation = "DoNotEchoConfirmation723";
        body["newPassword"] = shortPassword;
        body["confirmPassword"] = confirmation;
        var token = path.StartsWith("/auth/") ? await EndpointContract.ValidResetToken(env) : "";
        if (token.Length > 0) body["resetToken"] = token;
        using var response = await env.Send(browser, route, body: body);
        var problem = await ContractAssert.Problem(response, 422, "PASSWORD_POLICY", ["newPassword", "confirmPassword"],
            shortPassword, confirmation, token);
        var message = Assert.Single(problem.GetProperty("errors").GetProperty("newPassword").EnumerateArray()).GetString();
        Assert.Contains("10", message);
        Assert.Contains("chữ", message);
        Assert.Contains("số", message);
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.password_history"));
    }

    [Fact]
    public async Task Failed_logout_still_sends_expired_access_and_refresh_cookies()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = await env.Login("contractstaff");
        var access = browser.Cookie(TestBrowser.AccessCookie);
        var refresh = browser.Cookie(TestBrowser.RefreshCookie);
        await env.Identity.Sql("""
            CREATE FUNCTION audit.contract_logout_failure() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.action='LOGOUT' THEN RAISE EXCEPTION 'Contract audit fault'; END IF;
                RETURN NEW;
            END;
            $$;
            CREATE TRIGGER contract_logout_failure BEFORE INSERT ON audit.audit_events
            FOR EACH ROW EXECUTE FUNCTION audit.contract_logout_failure();
            """);
        using var logout = await browser.Write(HttpMethod.Post, "/auth/logout");
        await ContractAssert.Problem(logout, 500, "INTERNAL_ERROR", [], access, refresh);
        var cookies = logout.Headers.GetValues("Set-Cookie").ToArray();
        Assert.Contains(cookies, value => Expired(value, TestBrowser.AccessCookie, "/"));
        Assert.Contains(cookies, value => Expired(value, TestBrowser.RefreshCookie, "/api/v1/auth"));
    }

    private static bool Expired(string value, string name, string path)
    {
        var fields = value.Split(';', StringSplitOptions.TrimEntries);
        return fields[0] == name + "=" && fields.Contains("path=" + path, StringComparer.OrdinalIgnoreCase) &&
            fields.Any(field => field.StartsWith("expires=", StringComparison.OrdinalIgnoreCase) &&
                DateTimeOffset.TryParse(field[8..], out var date) && date < DateTimeOffset.UtcNow);
    }
}
