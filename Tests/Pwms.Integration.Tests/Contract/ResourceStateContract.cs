namespace Pwms.Integration.Tests.Contract;

public sealed class ResourceStateContract(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData("inactive")]
    [InlineData("locked")]
    [InlineData("expired temporary password")]
    [InlineData("unknown")]
    public async Task Login_does_not_disclose_why_credentials_are_rejected(string state)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        var api = env.Identity;
        const string user = "loginstate";
        if (state != "unknown")
        {
            var actor = await api.SeedUser(user, "WAREHOUSE_STAFF",
                active: state != "inactive", mustChange: state == "expired temporary password");
            var id = ("id", (object)actor);
            if (state == "locked") await api.Sql("UPDATE iam.users SET lockout_end=now()+interval '15 minutes' WHERE id=@id", id);
            if (state == "expired temporary password") api.Clock.Advance(TimeSpan.FromHours(72) + TimeSpan.FromSeconds(1));
        }
        using var browser = env.Browser();
        using var response = await browser.Login(user);
        await ContractAssert.Problem(response, 401, "INVALID_CREDENTIALS", []);
        Assert.Empty(browser.Cookie(TestBrowser.AccessCookie));
        Assert.Empty(browser.Cookie(TestBrowser.RefreshCookie));
    }

    [Theory]
    [InlineData("code", "CONTRACT_ROLE")]
    [InlineData("name", "VAI TRÒ KIỂM THỬ")]
    public async Task Role_clone_rejects_duplicate_identifiers_without_creating_a_role(string field, string value)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var admin = await env.Login();
        var route = ContractRoutes.Find("POST", "/roles");
        var body = env.Json(route);
        body[field] = value;
        using var response = await env.Send(admin, route, body: body);
        await ContractAssert.Problem(response, 409, "DUPLICATE_VALUE", []);
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.roles WHERE code='CLONED'"));
    }

    [Fact]
    public async Task Inactive_users_do_not_receive_invitation_until_activation()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var admin = await env.Login();
        var route = ContractRoutes.Find("POST", "/users");
        var body = env.Json(route);
        body["isActive"] = false;
        using var response = await env.Send(admin, route, body: body);
        var created = await ContractAssert.Success(response, 201);
        Assert.False(created.GetProperty("isActive").GetBoolean());
        var id = created.GetProperty("id").GetGuid();
        body["userName"] = "activecontrol";
        body["employeeCode"] = "ACTIVE01";
        body["email"] = "activecontrol@example.test";
        body["isActive"] = true;
        using var control = await env.Send(admin, route, body: body);
        await ContractAssert.Success(control, 201);
        await env.Identity.Mail.WaitFor("activecontrol@example.test", "Thông tin đăng nhập");
        Assert.Equal(1, env.Identity.Mail.Count("Thông tin đăng nhập"));
        using var activated = await env.Send(admin, ContractRoutes.Find("POST", "/users/{id}/activate"), $"/users/{id}/activate");
        Assert.True((await ContractAssert.Success(activated, 200)).GetProperty("isActive").GetBoolean());
        await env.Identity.Mail.WaitFor("created@example.test", "Thông tin đăng nhập");
        Assert.Equal(2, env.Identity.Mail.Count("Thông tin đăng nhập"));
    }

    [Fact]
    public async Task Resend_invitation_before_sixty_seconds_is_rate_limited()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        await env.Identity.Sql("UPDATE iam.users SET activated_at=NULL WHERE id=@id", ("id", env.UserId));
        using var admin = await env.Login();
        using var response = await env.Send(admin, ContractRoutes.Find("POST", "/users/{id}/resend-invitation"));
        await ContractAssert.Problem(response, 429, "TOO_MANY_REQUESTS", []);
        ContractAssert.RetryAfter(response);
        Assert.Equal(1, await env.Identity.Sql("SELECT version FROM iam.users WHERE id=@id", ("id", env.UserId)));
    }

    [Fact]
    public async Task Avatar_at_exact_byte_limit_is_accepted_and_can_be_downloaded()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = await env.Login("contractstaff");
        var image = new byte[2 * 1024 * 1024];
        ContractEnvironment.Png.CopyTo(image, 0);
        using var uploaded = await browser.Request(HttpMethod.Put, "/profile/avatar",
            ContractEnvironment.Upload(image, "limit.png", "image/png"), await browser.Csrf());
        await ContractAssert.Success(uploaded, 204);
        using var downloaded = await browser.Get("/profile/avatar");
        Assert.Equal(200, (int)downloaded.StatusCode);
        Assert.Equal("image/png", downloaded.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", Assert.Single(downloaded.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal(image, await downloaded.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Ten_character_password_is_accepted_without_trimming()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = await env.Login("contractstaff");
        const string newPassword = " Abc12345 ";
        using var change = await browser.Write(HttpMethod.Put, "/profile/password", new
        {
            currentPassword = ContractAssert.Password, newPassword, confirmPassword = newPassword
        });
        await ContractAssert.Success(change, 204);
        using var login = await browser.Login("contractstaff", newPassword);
        await ContractAssert.Success(login, 200);
        using var trimmed = await browser.Login("contractstaff", newPassword.Trim());
        await ContractAssert.Problem(trimmed, 401, "INVALID_CREDENTIALS", [], newPassword.Trim());
    }
}
