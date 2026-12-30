namespace Pwms.Integration.Tests.Contract;

internal static partial class SuccessCases
{
    private static async Task Roles(ContractEnvironment env, ContractRoute route, TestBrowser admin)
    {
        var key = ("id", (object)env.RoleId);
        if (route.Path.EndsWith("/activate"))
            await env.Identity.Sql("UPDATE iam.roles SET is_active=false WHERE id=@id", key);
        using var response = await env.Send(admin, route);
        var view = await ContractAssert.Success(response, route.Status);
        switch (route.Method, route.Path)
        {
            case ("GET", "/roles"):
                ContractAssert.Page(view);
                Assert.Contains(view.GetProperty("items").EnumerateArray(), role => role.GetProperty("id").GetGuid() == env.RoleId);
                break;
            case ("GET", "/permissions"):
                Assert.Equal(new[] { "AUDIT_VIEW", "CONFIG_MANAGE", "ROLE_MANAGE", "USER_MANAGE" },
                    view.EnumerateArray().Select(x => x.GetProperty("code").GetString()).Order());
                break;
            case ("POST", "/roles"):
                var clone = view.GetProperty("id").GetGuid();
                Assert.Equal($"/api/v1/roles/{clone}", response.Headers.Location?.AbsolutePath);
                Assert.Equal("CLONED", view.GetProperty("code").GetString());
                Assert.False(view.GetProperty("isSystem").GetBoolean());
                Assert.Equal("CLONED", await env.Identity.Sql("SELECT code FROM iam.roles WHERE id=@id", ("id", clone)));
                break;
            default:
                Assert.Equal(env.RoleId, view.GetProperty("id").GetGuid());
                var version = route.Writes ? 2 : 1;
                Assert.Equal(version, view.GetProperty("version").GetInt32());
                Assert.Equal(version, await env.Identity.Sql("SELECT version FROM iam.roles WHERE id=@id", key));
                if (route.Path.EndsWith("/permissions"))
                {
                    Assert.Equal(env.PermissionId, Assert.Single(view.GetProperty("permissions").EnumerateArray()).GetProperty("id").GetGuid());
                    Assert.Equal(env.PermissionId, await env.Identity.Sql("SELECT permission_id FROM iam.role_permissions WHERE role_id=@id", key));
                }
                if (route.Path.EndsWith("/activate") || route.Path.EndsWith("/deactivate"))
                {
                    var active = route.Path.EndsWith("/activate");
                    Assert.Equal(active, view.GetProperty("isActive").GetBoolean());
                    Assert.Equal(active, await env.Identity.Sql("SELECT is_active FROM iam.roles WHERE id=@id", key));
                }
                if (route.Method == "PUT" && route.Path == "/roles/{id}")
                {
                    Assert.Equal("Vai trò chỉnh sửa", view.GetProperty("name").GetString());
                    Assert.Equal("Vai trò chỉnh sửa", await env.Identity.Sql("SELECT name FROM iam.roles WHERE id=@id", key));
                }
                break;
        }
    }

    private static async Task Oversight(ContractEnvironment env, ContractRoute route, TestBrowser admin)
    {
        var api = env.Identity;
        using var response = await env.Send(admin, route);
        if (route.Path == "/audit-events/export")
        {
            Assert.Equal(200, (int)response.StatusCode);
            Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains("CONTRACT_CHECK", await response.Content.ReadAsStringAsync());
            Assert.Equal(1L, await api.Sql("SELECT count(*) FROM audit.audit_events WHERE action='AUDIT_EXPORTED'"));
            return;
        }

        var view = await ContractAssert.Success(response, route.Status);
        switch (route.Method, route.Path)
        {
            case ("GET", "/audit-events"):
                ContractAssert.Page(view);
                Assert.Contains(view.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == env.AuditId);
                break;
            case ("GET", "/audit-events/{id}"):
                Assert.Equal(env.AuditId, view.GetProperty("event").GetProperty("id").GetGuid());
                Assert.Equal("contract-trace", view.GetProperty("event").GetProperty("traceId").GetString());
                break;
            case ("GET", "/audit-events/summary"):
                var today = api.Clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).ToString("yyyy-MM-dd");
                Assert.Equal(today, view.GetProperty("day").GetString());
                Assert.Equal(1, view.GetProperty("countsByAction").GetProperty("CONTRACT_CHECK").GetInt32());
                break;
            case ("GET", "/audit-events/daily"):
                Assert.Equal(7, view.GetArrayLength());
                Assert.True(view[6].GetProperty("total").GetInt32() > 0);
                break;
            case ("GET", "/security-settings/revisions"):
                ContractAssert.Page(view);
                Assert.Equal(1, Assert.Single(view.GetProperty("items").EnumerateArray()).GetProperty("version").GetInt32());
                break;
            default:
                var version = route.Writes ? 2 : 1;
                Assert.Equal(version, view.GetProperty("version").GetInt32());
                Assert.Equal(10, view.GetProperty("value").GetProperty("passwordMinLength").GetInt32());
                Assert.Equal((long)version, await api.Sql("SELECT count(*) FROM iam.settings WHERE key='security'"));
                break;
        }
    }
}
