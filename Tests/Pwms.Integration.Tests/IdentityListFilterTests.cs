using System.Net;

namespace Pwms.Integration.Tests;

public sealed class IdentityListFilterTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Users_filter_by_activation_lock_and_department()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        await api.SeedUser("pending", "WAREHOUSE_STAFF", activated: false);
        var locked = await api.SeedUser("locked", "WAREHOUSE_STAFF");
        var expired = await api.SeedUser("expired", "WAREHOUSE_STAFF");
        await api.Sql("UPDATE iam.users SET lockout_end=now()+interval '1 hour', department='Điều hành' WHERE id=@id", ("id", locked));
        await api.Sql("UPDATE iam.users SET lockout_end=now()-interval '1 hour' WHERE id=@id", ("id", expired));
        using var browser = await SignIn(api);

        Assert.Equal(["pending"], await Names(browser, "/users?isActivated=false"));
        Assert.Equal(["admin", "expired", "locked"], await Names(browser, "/users?isActivated=true"));
        Assert.Equal(["locked"], await Names(browser, "/users?isLocked=true"));
        Assert.Equal(["admin", "expired", "pending"], await Names(browser, "/users?isLocked=false"));
        Assert.Equal(["locked"], await Names(browser, "/users?department=" + Uri.EscapeDataString(" điều ")));
        Assert.Empty(await Names(browser, "/users?isLocked=true&isActivated=false"));
    }

    [Fact]
    public async Task Several_values_of_one_condition_mean_any_of_them()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        foreach (var (name, role, department) in new[]
                 {
                     ("keeper", "WAREHOUSE_STAFF", "Kho A"), ("other", "WAREHOUSE_STAFF", "Kho AB"),
                     ("operator", "OPERATIONS_STAFF", "Kho A"),
                 })
        {
            var id = await api.SeedUser(name, role);
            await api.Sql("UPDATE iam.users SET department=@department WHERE id=@id", ("department", department), ("id", id));
        }

        using var browser = await SignIn(api);
        var staff = await RoleId("WAREHOUSE_STAFF");
        var admin = await RoleId("SYSTEM_ADMIN");
        Assert.Equal(["admin", "keeper", "other"], await Names(browser, $"/users?roleId={staff}&roleId={admin}"));
        Assert.Equal(["keeper", "operator"], await Names(browser, "/users?departments=Kho%20A"));
        Assert.Equal(["keeper", "operator", "other"], await Names(browser, "/users?departments=Kho%20A&departments=Kho%20AB"));
        Assert.Equal(["keeper"], await Names(browser, $"/users?departments=Kho%20A&roleId={staff}"));

        var permission = await api.Sql("SELECT id FROM iam.permissions WHERE code='USER_MANAGE'");
        Assert.Contains("SYSTEM_ADMIN", await Names(browser, $"/roles?permissionId={permission}", "code"));
        Assert.DoesNotContain("WAREHOUSE_STAFF", await Names(browser, $"/roles?permissionId={permission}", "code"));
        await TestBrowser.Code(await browser.Get("/users?" + string.Concat(Enumerable.Repeat($"roleId={staff}&", 101))),
            422, "VALIDATION_FAILED");
        // PostgreSQL cannot store this character.
        await TestBrowser.Code(await browser.Get("/users?departments=%00"), 422, "VALIDATION_FAILED");
        await TestBrowser.Code(await browser.Get("/users/summary?departments=%00"), 422, "VALIDATION_FAILED");
        Assert.Empty(await Names(browser, "/users?departments=" + Uri.EscapeDataString("😀")));

        async Task<object?> RoleId(string code) => await api.Sql("SELECT id FROM iam.roles WHERE code=@code", ("code", code));
    }

    [Fact]
    public async Task Roles_filter_by_system_flag()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        await api.Sql("""
            INSERT INTO iam.roles (code,name,normalized_name,is_system,is_active,version)
                VALUES ('CUSTOM','Tùy chỉnh','TÙY CHỈNH',false,true,1)
            """);
        using var browser = await SignIn(api);

        Assert.Equal(["CUSTOM"], await Names(browser, "/roles?isSystem=false", "code"));
        Assert.Equal(4, (await Names(browser, "/roles?isSystem=true", "code")).Length);
    }

    [Fact]
    public async Task Sessions_filter_by_state_device_and_period_for_the_owner_only()
    {
        await using var api = await postgres.IsolatedApi();
        var admin = await api.SeedUser("admin", "SYSTEM_ADMIN");
        var staff = await api.SeedUser("staff", "WAREHOUSE_STAFF");
        await AddSession(admin, "revoked", "10.0.0.1", "now()", "NULL");
        await AddSession(admin, "expired", "10.0.0.2", "NULL", "now()-interval '1 minute'");
        await AddSession(admin, "idle", "10.0.0.3", "NULL", "NULL");
        await AddSession(staff, "foreign", "10.0.0.1", "NULL", "NULL");
        using var browser = await SignIn(api);

        Assert.True(Assert.Single(await Items(browser, "/profile/sessions?isActive=true")).GetProperty("isCurrent").GetBoolean());
        Assert.Equal(["expired", "idle", "revoked"], await Names(browser, "/profile/sessions?isActive=false", "userAgent"));
        Assert.Equal(["revoked"], await Names(browser, "/profile/sessions?search=REVOKED", "userAgent"));
        Assert.Equal(["revoked"], await Names(browser, "/profile/sessions?search=10.0.0.1", "userAgent"));
        Assert.Equal(["expired", "idle", "revoked"], await Names(browser,
            "/profile/sessions?to=" + Moment(DateTimeOffset.Now.AddDays(-1)), "userAgent"));
        Assert.Single(await Items(browser, "/profile/sessions?from=" + Moment(DateTimeOffset.Now.AddDays(-1))));

        Task AddSession(Guid user, string agent, string ip, string revoked, string expires) => api.Sql($"""
            INSERT INTO iam.user_sessions (id,user_id,created_at,expires_at,revoked_at,ip,user_agent)
                VALUES (uuidv7(),@user,now()-interval '2 days',COALESCE({expires},now()+interval '1 day'),{revoked},@ip,@agent)
            """, ("user", user), ("ip", ip), ("agent", agent));
    }

    [Fact]
    public async Task Security_revisions_filter_by_reason_and_period()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        await api.Sql("""
            INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
                SELECT key,2,value_json,'Siết chính sách',now()+interval '2 days' FROM iam.settings WHERE version=1
            """);
        using var browser = await SignIn(api);
        const string route = "/security-settings/revisions";
        var tomorrow = Moment(DateTimeOffset.Now.AddDays(1));

        Assert.Equal(2, Version(await Items(browser, route + "?search=" + Uri.EscapeDataString("SIẾT"))));
        Assert.Equal(2, Version(await Items(browser, route + "?search=siet")));
        Assert.Equal(2, (await TestBrowser.Json(await browser.Get(route))).GetProperty("items")[0].GetProperty("version").GetInt32());
        Assert.Equal(1, (await TestBrowser.Json(await browser.Get(route + "?sort=version"))).GetProperty("items")[0]
            .GetProperty("version").GetInt32());
        Assert.Equal(2, Version(await Items(browser, route + "?from=" + tomorrow)));
        Assert.Equal(1, Version(await Items(browser, route + "?to=" + tomorrow)));

        static int Version(System.Text.Json.JsonElement[] items) => Assert.Single(items).GetProperty("version").GetInt32();
    }

    private static async Task<TestBrowser> SignIn(IdentityFixture api)
    {
        var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        return browser;
    }

    // Keeps the local offset so that the API has to convert it to UTC.
    private static string Moment(DateTimeOffset value) =>
        Uri.EscapeDataString(value.ToOffset(TimeSpan.FromHours(7)).ToString("yyyy-MM-ddTHH:mm:sszzz"));

    private static async Task<System.Text.Json.JsonElement[]> Items(TestBrowser browser, string path)
    {
        var response = await browser.Get(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await TestBrowser.Json(response);
        var items = page.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(items.Length, page.GetProperty("totalCount").GetInt32());
        return items;
    }

    private static async Task<string[]> Names(TestBrowser browser, string path, string field = "fullName") =>
        [.. (await Items(browser, path)).Select(item => item.GetProperty(field).GetString()!).Order(StringComparer.Ordinal)];
}
