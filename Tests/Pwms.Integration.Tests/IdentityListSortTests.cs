using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pwms.Persistence;

namespace Pwms.Integration.Tests;

public sealed class IdentityListSortTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData("nguyen", "Nguyễn Văn Đức", true)]
    [InlineData("ĐỨC", "nguyen van duc", true)]
    [InlineData("  thủ đức ", "Kho Thu Duc", true)]
    [InlineData("a.c", "abc", false)]
    [InlineData("50% (x)", "Giảm 50% (X)", true)]
    public void Search_ignores_accents_and_reads_symbols_literally(string search, string text, bool found) =>
        Assert.Equal(found, Regex.IsMatch(text, SearchPattern.IgnoringAccents(search), RegexOptions.IgnoreCase));

    [Fact]
    public async Task Users_search_without_accents_and_sort_both_ways()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        await Rename("first", "Đỗ An", "Kho Thủ Đức");
        await Rename("second", "Dương Bình", "Kế toán");
        await Rename("third", "Ánh Dương", "Điều hành");
        using var browser = await SignIn(api);

        Assert.Equal(["Dương Bình", "Ánh Dương"], await Names(browser, "/users?search=duong&sort=-fullName"));
        Assert.Equal(["admin", "Ánh Dương", "Dương Bình", "Đỗ An"], await Names(browser, "/users?sort=fullName"));
        Assert.Equal(["Đỗ An"], await Names(browser, "/users?department=thu%20duc"));
        Assert.Equal("Ánh Dương", (await Names(browser, "/users?sort=-createdAt"))[0]);
        await TestBrowser.Code(await browser.Get("/users?sort=email"), 422, "VALIDATION_FAILED");

        async Task Rename(string name, string fullName, string department)
        {
            var id = await api.SeedUser(name, "WAREHOUSE_STAFF");
            await api.Sql("UPDATE iam.users SET full_name=@name, department=@department, created_at=clock_timestamp() WHERE id=@id",
                ("name", fullName), ("department", department), ("id", id));
        }
    }

    [Fact]
    public async Task User_summary_puts_every_account_in_one_state()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        await api.SeedUser("pending", "WAREHOUSE_STAFF", activated: false);
        var locked = await api.SeedUser("locked", "WAREHOUSE_STAFF", activated: false);
        var left = await api.SeedUser("left", "WAREHOUSE_STAFF");
        await api.Sql("UPDATE iam.users SET lockout_end=now()+interval '1 hour' WHERE id IN (@locked,@left)",
            ("locked", locked), ("left", left));
        await api.Sql("UPDATE iam.users SET is_active=false, deactivation_reason='Nghỉ việc' WHERE id=@id", ("id", left));
        using var browser = await SignIn(api);

        Assert.Equal("4 1 1 1 1", await Counts("/users/summary"));
        Assert.Equal("1 0 0 1 0", await Counts("/users/summary?search=lock"));
        Assert.Equal("0 0 0 0 0", await Counts("/users/summary?department=missing"));

        async Task<string> Counts(string path)
        {
            var view = await TestBrowser.Json(await browser.Get(path));
            return string.Join(' ', new[] { "total", "active", "invited", "locked", "inactive" }.Select(n => view.GetProperty(n).GetInt32()));
        }
    }

    [Fact]
    public async Task Roles_show_their_members_in_the_list_only()
    {
        await using var api = await postgres.IsolatedApi();
        var admin = await api.SeedUser("admin", "SYSTEM_ADMIN");
        for (var i = 1; i <= 6; i++) await api.SeedUser("staff" + i, "WAREHOUSE_STAFF");
        using var browser = await SignIn(api);

        var roles = await Items(browser, "/roles?sort=-memberCount");
        Assert.Equal("WAREHOUSE_STAFF", roles[0].GetProperty("code").GetString());
        Assert.Equal(6, roles[0].GetProperty("memberCount").GetInt32());
        Assert.Equal(5, roles[0].GetProperty("members").GetArrayLength());
        Assert.Equal(admin, Assert.Single(roles[1].GetProperty("members").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(0, roles[^1].GetProperty("memberCount").GetInt32());

        var detail = await TestBrowser.Json(await browser.Get("/roles/" + roles[0].GetProperty("id").GetGuid()));
        Assert.False(detail.TryGetProperty("members", out _));
    }

    [Theory]
    [InlineData("ROLE_MANAGE", false)]
    [InlineData("USER_MANAGE", true)]
    public async Task Role_members_are_named_only_to_account_managers(string permission, bool named)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "OPERATIONS_STAFF");
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        await api.Sql("""
            INSERT INTO iam.role_permissions SELECT r.id,p.id FROM iam.roles r CROSS JOIN iam.permissions p
            WHERE r.code='OPERATIONS_STAFF' AND p.code=@permission
            """, ("permission", permission));
        using var browser = await SignIn(api);

        var roles = await Items(browser, "/roles");
        Assert.All(roles, role => Assert.Equal(named, role.TryGetProperty("members", out _)));
        Assert.Equal(1, roles.Single(r => r.GetProperty("code").GetString() == "WAREHOUSE_STAFF").GetProperty("memberCount").GetInt32());
    }

    [Fact]
    public async Task Audit_days_follow_the_vietnamese_calendar_and_events_sort_both_ways()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        // 17:00 UTC is midnight in Vietnam.
        await Event("2026-03-01T16:59:59Z", "LOGIN", true);
        await Event("2026-03-01T17:00:00Z", "LOGIN", false);
        await Event("2026-03-02T10:00:00Z", "USER_UPDATED", true);
        using var browser = await SignIn(api);

        var days = (await TestBrowser.Json(await browser.Get("/audit-events/daily?from=2026-03-01&to=2026-03-03")))
            .EnumerateArray().ToArray();
        Assert.Equal(["2026-03-01", "2026-03-02", "2026-03-03"], days.Select(d => d.GetProperty("day").GetString()!));
        Assert.Equal([(1, 0, 1, 0), (2, 1, 0, 1), (0, 0, 0, 0)], days.Select(d => (Number(d, "total"), Number(d, "failed"),
            Number(d, "successfulLogins"), Number(d, "failedLogins"))));

        const string period = "/audit-events?from=2026-03-01T00:00:00Z&to=2026-03-03T00:00:00Z";
        Assert.Equal("USER_UPDATED", (await Items(browser, period))[0].GetProperty("action").GetString());
        Assert.Equal("USER_UPDATED", (await Items(browser, period + "&sort=occurredAt"))[2].GetProperty("action").GetString());

        Assert.Equal(3, (await Items(browser, period + "&action=LOGIN&action=USER_UPDATED")).Length);
        Assert.Equal(3, (await Items(browser, period + "&action=LOGIN&targetType=USER")).Length);
        Assert.Equal(2, (await Items(browser, period + "&action=LOGIN&targetType=ROLE")).Length);

        Task Event(string at, string action, bool succeeded) => api.Sql("""
            INSERT INTO audit.audit_events (id,occurred_at,action,target_type,succeeded,trace_id)
                VALUES (uuidv7(),@at::timestamptz,@action,'USER',@succeeded,'sort-test')
            """, ("at", at), ("action", action), ("succeeded", succeeded));
        static int Number(JsonElement day, string name) => day.GetProperty(name).GetInt32();
    }

    private static async Task<TestBrowser> SignIn(IdentityFixture api)
    {
        var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        return browser;
    }

    private static async Task<JsonElement[]> Items(TestBrowser browser, string path)
    {
        var response = await browser.Get(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. (await TestBrowser.Json(response)).GetProperty("items").EnumerateArray()];
    }

    private static async Task<string[]> Names(TestBrowser browser, string path) =>
        [.. (await Items(browser, path)).Select(item => item.GetProperty("fullName").GetString()!)];
}
