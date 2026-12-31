namespace Pwms.Integration.Tests.Contract;

internal static partial class SuccessCases
{
    private static async Task Profile(ContractEnvironment env, ContractRoute route)
    {
        var api = env.Identity;
        using var browser = await env.Login("contractstaff");
        var id = ("id", (object)env.UserId);
        var path = env.Path(route);
        if (route.Path == "/profile/avatar" && route.Method != "PUT")
        {
            using var upload = await env.Send(browser, ContractRoutes.Find("PUT", "/profile/avatar"));
            await ContractAssert.Success(upload, 204);
        }
        if (route.Path.Contains("{id}"))
        {
            using var other = await env.Login("contractstaff");
            var session = (Guid)(await api.Sql("""
                SELECT id FROM iam.user_sessions WHERE user_id=@id ORDER BY created_at DESC, id DESC LIMIT 1
                """, id))!;
            path = env.Path(route, session.ToString());
        }

        using var response = await env.Send(browser, route, path);
        if (route.Path == "/profile/avatar" && route.Method == "GET")
        {
            await AvatarFile(response);
            return;
        }
        var view = await ContractAssert.Success(response, route.Status);
        switch (route.Method, route.Path)
        {
            case ("GET", "/profile"):
                User(view, env.UserId, 1);
                Assert.Equal("contractstaff@example.test", view.GetProperty("email").GetString());
                Assert.True(view.GetProperty("isActivated").GetBoolean());
                break;
            case ("PUT", "/profile"):
                User(view, env.UserId, 2);
                Assert.Equal("+84900000001", view.GetProperty("phoneNumber").GetString());
                Assert.Equal("+84900000001", await api.Sql("SELECT phone_number FROM iam.users WHERE id=@id", id));
                Assert.Equal(2, await api.Sql("SELECT version FROM iam.users WHERE id=@id", id));
                break;
            case ("PUT", "/profile/password"):
                Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.password_history WHERE user_id=@id", id));
                using (var login = await browser.Login("contractstaff", ContractAssert.NewPassword))
                    await ContractAssert.Success(login, 200);
                break;
            case ("PUT", "/profile/avatar"):
                using (var avatar = await browser.Get("/profile/avatar")) await AvatarFile(avatar);
                Assert.Equal(true, await api.Sql("SELECT avatar_key IS NOT NULL FROM iam.users WHERE id=@id", id));
                break;
            case ("DELETE", "/profile/avatar"):
                using (var missing = await browser.Get("/profile/avatar"))
                    await ContractAssert.Problem(missing, 404, "NOT_FOUND", []);
                Assert.Equal(true, await api.Sql("SELECT avatar_key IS NULL FROM iam.users WHERE id=@id", id));
                break;
            case ("GET", "/profile/sessions"):
                ContractAssert.Page(view);
                Assert.Single(view.GetProperty("items").EnumerateArray());
                Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.user_sessions WHERE user_id=@id AND revoked_at IS NULL", id));
                break;
            case ("DELETE", "/profile/sessions/{id}"):
                Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.user_sessions WHERE user_id=@id AND revoked_at IS NOT NULL", id));
                Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.user_sessions WHERE user_id=@id AND revoked_at IS NULL", id));
                break;
        }
    }

    private static async Task AvatarFile(HttpResponseMessage response)
    {
        Assert.Equal(200, (int)response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(ContractEnvironment.Png, await response.Content.ReadAsByteArrayAsync());
    }
}
