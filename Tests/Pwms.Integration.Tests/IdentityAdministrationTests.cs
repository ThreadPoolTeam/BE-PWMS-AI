using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Authentication.Presentation;
using Microsoft.Extensions.Configuration;

namespace Pwms.Integration.Tests;

public sealed class IdentityAdministrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Parallel_role_removals_cannot_remove_both_administrators()
    {
        await using var api = await postgres.IsolatedApi();
        var a = await api.SeedUser("admin-a", "SYSTEM_ADMIN");
        var b = await api.SeedUser("admin-b", "SYSTEM_ADMIN");
        var worker = await api.RoleId("WAREHOUSE_STAFF");
        using var first = api.Browser();
        using var second = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await first.Login("admin-a")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await second.Login("admin-b")).StatusCode);
        var results = await Task.WhenAll(
            first.Write(HttpMethod.Put, $"/users/{b}/roles", new { version = 1, roleIds = new[] { worker }, reason = "Điều chuyển" }),
            second.Write(HttpMethod.Put, $"/users/{a}/roles", new { version = 1, roleIds = new[] { worker }, reason = "Điều chuyển" }));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Conflict);
        Assert.Equal(1L, await api.Sql("""
            SELECT count(*) FROM iam.user_roles ur JOIN iam.roles r ON r.id=ur.role_id WHERE r.code='SYSTEM_ADMIN'
            """));
    }

    [Fact]
    public async Task Last_administrator_and_version_conflict_are_transactional()
    {
        await using var api = await postgres.IsolatedApi();
        var admin = await api.SeedUser("admin-a", "SYSTEM_ADMIN");
        var worker = await api.SeedUser("worker", "WAREHOUSE_STAFF");
        var role = await api.RoleId("WAREHOUSE_STAFF");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin-a")).StatusCode);
        await TestBrowser.Code(await browser.Write(HttpMethod.Put, $"/users/{admin}/roles",
            new { version = 1, roleIds = new[] { role }, reason = "Điều chuyển" }), 409, "LAST_ADMIN");
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM audit.audit_events WHERE action='USER_ROLES_CHANGED'"));

        var update = new { version = 1, employeeCode = "NV0001", email = "new@example.test",
            fullName = "Người dùng mới", department = "Kho", phoneNumber = "0900000000", reason = "Đổi email" };
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Put, $"/users/{worker}", update)).StatusCode);
        await TestBrowser.Code(await browser.Write(HttpMethod.Put, $"/users/{worker}", update), 409, "VERSION_CONFLICT");
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM audit.audit_events WHERE action='USER_UPDATED'"));
        Assert.False((bool)(await api.Sql("SELECT email_confirmed FROM iam.users WHERE id=@id", ("id", worker)))!);

        await TestBrowser.Code(await browser.Write(HttpMethod.Post, $"/users/{admin}/deactivate",
            new { version = 1, reason = "Kiểm tra" }), 409, "SELF_DEACTIVATION");
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, $"/roles/{role}/deactivate",
            new { version = 1, reason = "Kiểm tra" }), 409, "SYSTEM_ROLE");
    }

    [Fact]
    public async Task Administration_checks_permissions_of_existing_and_proposed_assignments()
    {
        await using var api = await postgres.IsolatedApi();
        var admin = await api.SeedUser("admin-a", "SYSTEM_ADMIN");
        await api.SeedUser("limited", "OPERATIONS_STAFF");
        var victim = await api.SeedUser("worker", "WAREHOUSE_STAFF");
        var adminRole = await api.RoleId("SYSTEM_ADMIN");
        await api.Sql("""
            INSERT INTO iam.role_permissions SELECT r.id,p.id FROM iam.roles r CROSS JOIN iam.permissions p
            WHERE r.code='OPERATIONS_STAFF' AND p.code IN ('USER_MANAGE','ROLE_MANAGE')
            """);
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("limited")).StatusCode);
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, $"/users/{admin}/revoke-sessions",
            new { version = 1, reason = "Kiểm tra quyền" }), 403, "FORBIDDEN");
        await TestBrowser.Code(await browser.Write(HttpMethod.Put, $"/users/{victim}/roles",
            new { version = 1, roleIds = new[] { adminRole }, reason = "Điều chuyển" }), 403, "FORBIDDEN");
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, "/roles",
            new { sourceRoleId = adminRole, code = "CLONE", name = "Vai trò thử nghiệm" }), 403, "FORBIDDEN");
        await api.Sql("""
            DELETE FROM iam.role_permissions USING iam.roles r, iam.permissions p
            WHERE role_id=r.id AND permission_id=p.id AND r.code='OPERATIONS_STAFF' AND p.code='USER_MANAGE'
            """);
        await TestBrowser.Code(await browser.Get("/users"), 403, "FORBIDDEN");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task System_administrator_role_cannot_lose_permissions(bool heldByAnotherRole)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin-a", "SYSTEM_ADMIN");
        var adminRole = await api.RoleId("SYSTEM_ADMIN");
        if (heldByAnotherRole)
            await api.Sql("""
                INSERT INTO iam.role_permissions SELECT r.id,p.id FROM iam.roles r CROSS JOIN iam.permissions p
                WHERE r.code='OPERATIONS_STAFF' AND p.code IN ('CONFIG_MANAGE','AUDIT_VIEW')
                """);
        var all = (Guid[])(await api.Sql("SELECT array_agg(id) FROM iam.permissions"))!;
        var reduced = (Guid[])(await api.Sql("SELECT array_agg(id) FROM iam.permissions WHERE code IN ('USER_MANAGE','ROLE_MANAGE')"))!;
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin-a")).StatusCode);

        await TestBrowser.Code(await browser.Write(HttpMethod.Put, $"/roles/{adminRole}/permissions",
            new { version = 1, permissionIds = reduced }), 409, "SYSTEM_ROLE");
        Assert.Equal((long)all.Length, await api.Sql("SELECT count(*) FROM iam.role_permissions WHERE role_id=@id", ("id", adminRole)));
        Assert.Equal(1, await api.Sql("SELECT version FROM iam.roles WHERE id=@id", ("id", adminRole)));
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM audit.audit_events WHERE action='ROLE_PERMISSIONS_CHANGED'"));

        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Put, $"/roles/{adminRole}/permissions",
            new { version = 1, permissionIds = all })).StatusCode);
    }

    [Fact]
    public async Task Other_system_roles_can_gain_and_lose_permissions()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin-a", "SYSTEM_ADMIN");
        var role = await api.RoleId("OPERATIONS_STAFF");
        var audit = (Guid)(await api.Sql("SELECT id FROM iam.permissions WHERE code='AUDIT_VIEW'"))!;
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin-a")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Put, $"/roles/{role}/permissions",
            new { version = 1, permissionIds = new[] { audit } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.Write(HttpMethod.Put, $"/roles/{role}/permissions",
            new { version = 2, permissionIds = Array.Empty<Guid>() })).StatusCode);
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.role_permissions WHERE role_id=@id", ("id", role)));
    }

    [Fact]
    public async Task Avatar_is_signature_validated_and_available_to_any_signed_in_account()
    {
        await using var api = await postgres.IsolatedApi();
        var owner = await api.SeedUser("person", "OPERATIONS_STAFF");
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        using var viewer = api.Browser();
        using var anonymous = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("person")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.Login("staff")).StatusCode);

        var invalid = await browser.Request(HttpMethod.Put, "/profile/avatar", Upload([60, 112, 62]), await browser.Csrf());
        await TestBrowser.Code(invalid, 422, "INVALID_AVATAR");
        var png = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4 };
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Request(HttpMethod.Put, "/profile/avatar",
            Upload(png), await browser.Csrf())).StatusCode);
        await TestBrowser.Code(await anonymous.Get($"/users/{owner}/avatar"), 401, "UNAUTHENTICATED");
        var image = await viewer.Get($"/users/{owner}/avatar");
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", image.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(png, await image.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Write(HttpMethod.Delete, "/profile/avatar")).StatusCode);
    }

    [Fact]
    public async Task Bootstrap_serializes_and_audit_events_reject_updates_deletes_and_truncation()
    {
        await using var api = await postgres.IsolatedApi();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CreateAdmin:Email"] = "admin@example.test",
            ["CreateAdmin:EmployeeCode"] = "ADM001",
            ["CreateAdmin:FullName"] = "Quản trị viên",
            ["CreateAdmin:Department"] = "Hệ thống",
            ["CreateAdmin:Password"] = TestBrowser.Password,
            ["CreateAdmin:ConfirmPassword"] = TestBrowser.Password,
        }).Build();
        using var output1 = new StringWriter();
        using var output2 = new StringWriter();
        var attempts = await Task.WhenAll(
            CreateAdminCommand.Run(api.Factory.Services, config, TextReader.Null, output1, TextWriter.Null),
            CreateAdminCommand.Run(api.Factory.Services, config, TextReader.Null, output2, TextWriter.Null));
        Assert.Equal(new[] { 0, 1 }, attempts.Order());
        Assert.Single(new[] { output1, output2 }, x => x.ToString().StartsWith("Đã tạo quản trị viên", StringComparison.Ordinal));
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM audit.audit_events WHERE action='ADMIN_BOOTSTRAPPED'"));
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.Get("/users")).StatusCode);

        foreach (var sql in new[] { "UPDATE audit.audit_events SET reason='changed'", "DELETE FROM audit.audit_events",
                     "TRUNCATE audit.audit_events" })
            await Assert.ThrowsAsync<Npgsql.PostgresException>(() => api.Sql(sql));
    }

    [Fact]
    public async Task Bootstrap_prompts_and_stores_vietnamese_without_losing_accents()
    {
        await using var api = await postgres.IsolatedApi();
        var config = new ConfigurationBuilder().Build();
        using var input = new StringReader(
            $"bootstrap@example.test\nVN0001\nNguyễn Thị Ánh\nQuản trị hệ thống\n{TestBrowser.Password}\n{TestBrowser.Password}\n");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var result = await CreateAdminCommand.Run(api.Factory.Services, config, input, output, error);
        Assert.Equal(0, result);
        Assert.Equal(string.Empty, error.ToString());
        Assert.Contains("Nhập lại mật khẩu", output.ToString());
        Assert.DoesNotContain(TestBrowser.Password, output.ToString());
        Assert.Equal("Nguyễn Thị Ánh", await api.Sql("SELECT full_name FROM iam.users WHERE email='bootstrap@example.test'"));
        Assert.Equal("Quản trị hệ thống", await api.Sql("SELECT department FROM iam.users WHERE email='bootstrap@example.test'"));
    }

    [Fact]
    public async Task Bootstrap_explains_a_rejected_password_and_creates_nothing()
    {
        await using var api = await postgres.IsolatedApi();
        using var input = new StringReader("bootstrap@example.test\nVN0001\nQuản trị viên\nKho\nNgan7\nKhac7\n");
        using var error = new StringWriter();
        Assert.Equal(1, await CreateAdminCommand.Run(api.Factory.Services, new ConfigurationBuilder().Build(), input, TextWriter.Null, error));
        Assert.Contains("từ 10 đến 128 ký tự", error.ToString());
        Assert.Contains("Mật khẩu xác nhận không khớp", error.ToString());
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.users"));
    }

    private static MultipartFormDataContent Upload(byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "File", "untrusted.jpg");
        return form;
    }
}
