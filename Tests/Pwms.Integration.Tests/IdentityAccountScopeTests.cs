using System.Net;
using ClosedXML.Excel;
using Pwms.Integration.Tests.Contract;

namespace Pwms.Integration.Tests;

public sealed class IdentityAccountScopeTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Administrator_manages_accounts_that_hold_business_permissions()
    {
        await using var api = await StartWithBusinessPermission();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        var manager = await api.SeedUser("manager", "AUTHORIZED_MANAGER");
        var managerRole = await api.RoleId("AUTHORIZED_MANAGER");
        var warehouseRole = await api.RoleId("WAREHOUSE_STAFF");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await browser.Write(HttpMethod.Post, "/users", new
        {
            email = "new-manager@example.test", employeeCode = "NV0100", fullName = "Quản lý mới", department = "Kho",
            isActive = true, roleIds = new[] { managerRole }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Put, $"/users/{manager}", new
        {
            version = 1, email = "manager@example.test", employeeCode = "manager", fullName = "Tên mới", department = "Kho"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Put, $"/users/{manager}/roles",
            new { version = 2, roleIds = new[] { managerRole, warehouseRole }, reason = "Điều chuyển" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Post, $"/users/{manager}/deactivate",
            new { version = 3, reason = "Nghỉ việc" })).StatusCode);

        var import = await browser.Request(HttpMethod.Post, "/users/import?dryRun=true",
            Workbook("AUTHORIZED_MANAGER"), await browser.Csrf());
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);
    }

    [Fact]
    public async Task Administrator_cannot_take_a_business_permission()
    {
        await using var api = await StartWithBusinessPermission();
        var admin = await api.SeedUser("admin", "SYSTEM_ADMIN");
        var adminRole = await api.RoleId("SYSTEM_ADMIN");
        var managerRole = await api.RoleId("AUTHORIZED_MANAGER");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);

        await TestBrowser.Code(await browser.Write(HttpMethod.Put, $"/users/{admin}/roles",
            new { version = 1, roleIds = new[] { adminRole, managerRole }, reason = "Điều chuyển" }), 403, "FORBIDDEN");
        var all = (Guid[])(await api.Sql("SELECT array_agg(id) FROM iam.permissions"))!;
        await TestBrowser.Code(await browser.Write(HttpMethod.Put, $"/roles/{adminRole}/permissions",
            new { version = 1, permissionIds = all }), 403, "FORBIDDEN");

        await api.Sql("INSERT INTO iam.user_roles VALUES (@admin,@role)", ("admin", admin), ("role", managerRole));
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Put, $"/users/{admin}/roles",
            new { version = 1, roleIds = new[] { adminRole, managerRole }, reason = "Điều chuyển" })).StatusCode);
    }

    [Theory]
    [InlineData("USER_MANAGE")]
    [InlineData("ROLE_MANAGE")]
    [InlineData("CONFIG_MANAGE")]
    [InlineData("AUDIT_VIEW")]
    public async Task Account_manager_stays_limited_by_each_administrative_permission(string permission)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        await api.SeedUser("limited", "OPERATIONS_STAFF");
        var target = await api.SeedUser("target", "WAREHOUSE_STAFF");
        await Grant(api, "OPERATIONS_STAFF", "USER_MANAGE");
        await Grant(api, "WAREHOUSE_STAFF", permission);
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("limited")).StatusCode);

        var response = await browser.Write(HttpMethod.Post, $"/users/{target}/deactivate",
            new { version = 1, reason = "Kiểm tra quyền" });
        Assert.Equal(permission == "USER_MANAGE" ? HttpStatusCode.OK : HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<IdentityFixture> StartWithBusinessPermission()
    {
        var api = await postgres.IsolatedApi();
        await api.Sql("""INSERT INTO iam.permissions (code,"group",name) VALUES ('PLAN_APPROVE_TEST','Kho','Duyệt phương án')""");
        await Grant(api, "AUTHORIZED_MANAGER", "PLAN_APPROVE_TEST");
        return api;
    }

    private static Task Grant(IdentityFixture api, string role, string permission) => api.Sql("""
        INSERT INTO iam.role_permissions SELECT r.id,p.id FROM iam.roles r CROSS JOIN iam.permissions p
        WHERE r.code=@role AND p.code=@permission
        """, ("role", role), ("permission", permission));

    private static MultipartFormDataContent Workbook(string role)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Người dùng");
        string[][] rows = [["Mã nhân viên", "Họ tên", "Email", "Số điện thoại", "Bộ phận", "Vai trò"],
            ["NV0200", "Quản lý nhập", "imported@example.test", "0900010000", "Kho", role]];
        for (var row = 0; row < rows.Length; row++)
            for (var column = 0; column < rows[row].Length; column++)
                sheet.Cell(row + 1, column + 1).Value = rows[row][column];
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return ContractEnvironment.Upload(stream.ToArray(), "users.xlsx", ContractEnvironment.Spreadsheet);
    }
}
