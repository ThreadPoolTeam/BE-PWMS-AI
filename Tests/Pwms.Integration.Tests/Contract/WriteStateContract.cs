namespace Pwms.Integration.Tests.Contract;

public sealed class WriteStateContract(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    public static IEnumerable<object[]> Versioned =>
        ContractRoutes.All.Where(route => route.Body == BodyKind.Json &&
            (route.Path.StartsWith("/security-settings") || route.Path.Contains("{id}") ||
                (route.Method, route.Path) == ("PUT", "/profile")))
        .Select(route => new object[] { route.Method, route.Path });

    [Theory, MemberData(nameof(Versioned))]
    public async Task Stale_version_is_a_conflict_with_no_change(string method, string path)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var admin = await env.Login();
        var route = ContractRoutes.Find(method, path);
        var table = path.StartsWith("/roles/") ? "roles" : "users";
        var id = table == "roles" ? env.RoleId : path == "/profile" ? env.AdminId : env.UserId;
        var settings = path.StartsWith("/security-settings");
        if (settings)
            await env.Identity.Sql("""
                INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
                    SELECT key,2,value_json,'Cập nhật trước',now() FROM iam.settings WHERE key='security' AND version=1
                """);
        else
            await env.Identity.Sql($"UPDATE iam.{table} SET version=2 WHERE id=@id", ("id", id));

        var statement = settings ? "SELECT max(version) FROM iam.settings WHERE key='security'"
            : $"SELECT version FROM iam.{table} WHERE id=@id";
        using var response = await env.Send(admin, route);
        await ContractAssert.Problem(response, 409, "VERSION_CONFLICT", []);
        Assert.Equal(2, await env.Identity.Sql(statement, ("id", id)));
    }

    [Theory]
    [InlineData(500, false, 200)]
    [InlineData(500, true, 200)]
    [InlineData(501, false, 422)]
    [InlineData(0, false, 422)]
    public async Task Import_counts_only_nonblank_data_rows(int rows, bool blankTail, int status)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var admin = await env.Login();
        using var response = await admin.Request(HttpMethod.Post, "/users/import",
            ContractEnvironment.Workbook(rows, blankTail: blankTail), await admin.Csrf());
        if (status == 200)
            Assert.Equal(rows, (await ContractAssert.Success(response, 200)).GetProperty("total").GetInt32());
        else
            await ContractAssert.Problem(response, status, "INVALID_SPREADSHEET", []);
        Assert.Equal(0L, await env.Identity.Sql("SELECT count(*) FROM iam.users WHERE user_name LIKE 'imported%'"));
    }

    [Fact]
    public async Task User_manager_sees_missing_and_another_owners_import_as_not_found()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        var owner = await env.Identity.SeedUser("importmanager", "CONTRACT_ROLE");
        await env.Identity.Sql("""
            INSERT INTO iam.role_permissions (role_id,permission_id) SELECT @role,id FROM iam.permissions WHERE code='USER_MANAGE';
            """, ("role", env.RoleId));
        using var browser = await env.Login("importmanager");
        using var existing = await browser.Get($"/users/imports/{env.ImportId}");
        using var absent = await browser.Get($"/users/imports/{Guid.NewGuid()}");
        var forbidden = await ContractAssert.Problem(existing, 404, "NOT_FOUND", []);
        var missing = await ContractAssert.Problem(absent, 404, "NOT_FOUND", []);
        Assert.Equal(missing.GetProperty("title").GetString(), forbidden.GetProperty("title").GetString());
        await env.Identity.Sql("UPDATE iam.user_imports SET created_by=@owner WHERE id=@id",
            ("owner", owner), ("id", env.ImportId));
        using var own = await browser.Get($"/users/imports/{env.ImportId}");
        Assert.Equal(env.ImportId, (await ContractAssert.Success(own, 200)).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Partial_grants_allow_role_listing_and_reject_admin_role_changes()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        await env.Identity.SeedUser("usersmanager", "CONTRACT_ROLE");
        await env.Identity.Sql("""
            INSERT INTO iam.role_permissions (role_id,permission_id) SELECT @role,id FROM iam.permissions WHERE code='USER_MANAGE'
            """, ("role", env.RoleId));
        using var browser = await env.Login("usersmanager");
        using var list = await browser.Get("/roles");
        ContractAssert.Page(await ContractAssert.Success(list, 200));
        using var denied = await env.Send(browser, ContractRoutes.Find("PUT", "/users/{id}/roles"),
            $"/users/{env.AdminId}/roles");
        await ContractAssert.Problem(denied, 403, "FORBIDDEN", []);
        Assert.Equal(1, await env.Identity.Sql("SELECT version FROM iam.users WHERE id=@id", ("id", env.AdminId)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Incomplete_administrator_cannot_replace_the_last_usable_administrator(bool confirmed, bool mustChange)
    {
        await using var env = await ContractEnvironment.Start(postgres);
        await env.Identity.SeedUser("incomplete", "SYSTEM_ADMIN", confirmed: confirmed, mustChange: mustChange);
        using var admin = await env.Login();
        using var response = await env.Send(admin, ContractRoutes.Find("PUT", "/users/{id}/roles"),
            $"/users/{env.AdminId}/roles");
        await ContractAssert.Problem(response, 409, "LAST_ADMIN", []);
        Assert.Equal(1, await env.Identity.Sql("SELECT version FROM iam.users WHERE id=@id", ("id", env.AdminId)));
    }
}
