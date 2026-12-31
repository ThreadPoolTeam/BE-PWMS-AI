using ClosedXML.Excel;

namespace Pwms.Integration.Tests.Contract;

internal static partial class SuccessCases
{
    private static async Task Users(ContractEnvironment env, ContractRoute route, TestBrowser admin)
    {
        var api = env.Identity;
        var id = ("id", (object)env.UserId);
        switch (route.Path)
        {
            case "/users/{id}/activate":
                await api.Sql("UPDATE iam.users SET is_active=false WHERE id=@id", id);
                break;
            case "/users/{id}/unlock":
                await api.Sql("UPDATE iam.users SET lockout_end=now()+interval '10 minutes',access_failed_count=5 WHERE id=@id", id);
                break;
            case "/users/{id}/reset-two-step":
                await api.Sql("INSERT INTO iam.authenticator_apps (user_id,protected_secret,created_at) VALUES (@id,'unused',now())", id);
                goto case "/users/{id}/revoke-sessions";
            case "/users/{id}/deactivate":
            case "/users/{id}/revoke-sessions":
                using (await env.Login("contractstaff")) { }
                break;
            case "/users/{id}/resend-invitation":
                await api.Sql("""
                    UPDATE iam.users SET activated_at=NULL,email_confirmed=false WHERE id=@id;
                    UPDATE iam.account_invitations SET queued_at=now()-interval '2 minutes' WHERE user_id=@id
                    """, id);
                break;
            case "/users/{id}/avatar":
                using (var staff = await env.Login("contractstaff"))
                using (var upload = await env.Send(staff, ContractRoutes.Find("PUT", "/profile/avatar")))
                    await ContractAssert.Success(upload, 204);
                break;
        }

        if (route.Path == "/users/import")
        {
            await Import(env, route, admin);
            return;
        }

        using var response = await env.Send(admin, route);
        switch (route.Path)
        {
            case "/users/{id}/avatar":
                await AvatarFile(response);
                return;
            case "/users/import-template":
                Assert.Equal(200, (int)response.StatusCode);
                Assert.Equal(ContractEnvironment.Spreadsheet, response.Content.Headers.ContentType?.MediaType);
                await using (var body = await response.Content.ReadAsStreamAsync())
                using (var workbook = new XLWorkbook(body))
                {
                    Assert.Equal(6, workbook.Worksheet(1).Row(1).CellsUsed().Count());
                    Assert.Contains(workbook.Worksheets.SelectMany(s => s.CellsUsed()), cell => cell.GetString() == "WAREHOUSE_STAFF");
                }
                return;
        }

        var view = await ContractAssert.Success(response, route.Status);
        switch (route.Method, route.Path)
        {
            case ("GET", "/users"):
                ContractAssert.Page(view);
                Assert.Contains(view.GetProperty("items").EnumerateArray(), row => row.GetProperty("id").GetGuid() == env.UserId);
                break;
            case ("GET", "/users/summary"):
                Assert.Equal(await api.Sql("SELECT count(*) FROM iam.users"), (long)view.GetProperty("total").GetInt32());
                break;
            case ("GET", "/users/departments"):
                Assert.Equal(await api.Sql("SELECT count(*) FROM iam.users"),
                    view.EnumerateArray().Sum(d => d.GetProperty("userCount").GetInt64()));
                break;
            case ("POST", "/users"):
                var created = view.GetProperty("id").GetGuid();
                Assert.Equal($"/api/v1/users/{created}", response.Headers.Location?.AbsolutePath);
                User(view, created, 1);
                Assert.False(view.GetProperty("emailConfirmed").GetBoolean());
                Assert.False(view.GetProperty("isActivated").GetBoolean());
                var invite = await api.Mail.WaitFor("created@example.test", "đã được tạo");
                Assert.NotEmpty(TestBrowser.ActivationToken(invite));
                Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.account_invitations WHERE user_id=@id", ("id", created)));
                Assert.Equal("0001", await api.Sql("SELECT employee_code FROM iam.users WHERE id=@id", ("id", created)));
                break;
            case ("GET", "/users/{id}"):
                User(view, env.UserId, 1);
                Assert.Equal("contractstaff@example.test", view.GetProperty("email").GetString());
                break;
            case ("PUT", "/users/{id}"):
                User(view, env.UserId, 2);
                Assert.Equal("Nguyễn Văn Bình", view.GetProperty("fullName").GetString());
                Assert.Equal("Nguyễn Văn Bình", await api.Sql("SELECT full_name FROM iam.users WHERE id=@id", id));
                break;
            case (_, "/users/{id}/roles"):
                User(view, env.UserId, 2);
                Assert.Equal(env.RoleId, Assert.Single(view.GetProperty("roles").EnumerateArray()).GetProperty("id").GetGuid());
                Assert.Equal(env.RoleId, await api.Sql("SELECT role_id FROM iam.user_roles WHERE user_id=@id", id));
                break;
            case (_, "/users/{id}/deactivate"):
            case (_, "/users/{id}/activate"):
                var active = route.Path.EndsWith("/activate");
                User(view, env.UserId, 2);
                Assert.Equal(active, view.GetProperty("isActive").GetBoolean());
                Assert.Equal(active, await api.Sql("SELECT is_active FROM iam.users WHERE id=@id", id));
                if (!active) Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.user_sessions WHERE user_id=@id AND revoked_at IS NULL", id));
                break;
            case (_, "/users/{id}/unlock"):
                User(view, env.UserId, 2);
                Assert.Equal(System.Text.Json.JsonValueKind.Null, view.GetProperty("lockoutEnd").ValueKind);
                Assert.Equal(true, await api.Sql("SELECT lockout_end IS NULL AND access_failed_count=0 FROM iam.users WHERE id=@id", id));
                break;
            case (_, "/users/{id}/reset-two-step"):
                User(view, env.UserId, 2);
                Assert.False(view.GetProperty("hasAuthenticatorApp").GetBoolean());
                Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.authenticator_apps"));
                Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.user_sessions WHERE user_id=@id AND revoked_at IS NOT NULL", id));
                break;
            case (_, "/users/{id}/revoke-sessions"):
                Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.user_sessions WHERE user_id=@id AND revoked_at IS NOT NULL", id));
                break;
            case (_, "/users/{id}/resend-invitation"):
                await api.Mail.WaitFor("contractstaff@example.test", "đã được tạo");
                Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.account_invitations WHERE user_id=@id", id));
                break;
            case (_, "/users/imports/{id}"):
                Assert.Equal(env.ImportId, view.GetProperty("id").GetGuid());
                Assert.Equal(1, view.GetProperty("total").GetInt32());
                Assert.Equal(1, view.GetProperty("pending").GetInt32());
                Assert.Empty(view.GetProperty("failedUsers").EnumerateArray());
                break;
        }
    }

    private static async Task Import(ContractEnvironment env, ContractRoute route, TestBrowser admin)
    {
        var api = env.Identity;
        using var preview = await env.Send(admin, route);
        var view = await ContractAssert.Success(preview, 200);
        Assert.Equal(1, view.GetProperty("total").GetInt32());
        Assert.Equal("0000", Assert.Single(view.GetProperty("users").EnumerateArray()).GetProperty("employeeCode").GetString());
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.users WHERE email='imported0@example.test'"));

        using var execute = await env.Send(admin, route, "/users/import?dryRun=false");
        var created = await ContractAssert.Success(execute, 201);
        var batch = created.GetProperty("id").GetGuid();
        Assert.Equal($"/api/v1/users/imports/{batch}", execute.Headers.Location?.AbsolutePath);
        Assert.Equal(1, await api.Sql("SELECT total FROM iam.user_imports WHERE id=@id", ("id", batch)));
        Assert.Equal("+84900010000", await api.Sql("SELECT phone_number FROM iam.users WHERE email='imported0@example.test'"));
        await api.Mail.WaitFor("imported0@example.test", "đã được tạo");
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.account_invitations WHERE import_id=@id", ("id", batch)));
    }
}
