namespace Pwms.Integration.Tests.Contract;

public sealed class AuditMutationContract(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task User_update_logs_changed_field_names_and_masks_contact_values()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = await env.Login();
        var route = ContractRoutes.Find("PUT", "/users/{id}");
        var body = env.Json(route);
        const string email = "changed.contact@example.test";
        const string phone = "0987654123";
        body["email"] = email;
        body["phoneNumber"] = phone;
        body["reason"] = "Đổi thông tin liên hệ";
        using var update = await env.Send(browser, route, body: body);
        await ContractAssert.Success(update, 200);
        var id = (Guid)(await env.Identity.Sql("""
            SELECT id FROM audit.audit_events WHERE action='USER_UPDATED' AND target_id=@id
            """, ("id", env.UserId)))!;
        using var response = await browser.Get($"/audit-events/{id}");
        var detail = await ContractAssert.Success(response, 200);
        var audit = detail.GetRawText();
        Assert.Contains("email", audit, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("phoneNumber", audit, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(email, audit);
        Assert.DoesNotContain(phone, audit);
        Assert.DoesNotContain("contractstaff@example.test", audit);
        Assert.Equal(email, await env.Identity.Sql("SELECT email FROM iam.users WHERE id=@id", ("id", env.UserId)));
    }

    [Fact]
    public async Task Real_import_records_each_created_user_and_role_in_the_audit_trail()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = await env.Login();
        using var created = await browser.Request(HttpMethod.Post, "/users/import?dryRun=false",
            ContractEnvironment.Workbook(2), await browser.Csrf());
        var batch = (await ContractAssert.Success(created, 201)).GetProperty("id").GetGuid();
        var key = new[] { ("id", (object)batch) };
        var audit = (string?)await env.Identity.Sql("""
            SELECT jsonb_agg(to_jsonb(e))::text FROM audit.audit_events e
            WHERE action='USERS_IMPORTED' AND target_id=@id OR target_id IN (
                SELECT user_id FROM iam.account_invitations WHERE import_id=@id
            )
            """, key);
        Assert.NotNull(audit);
        foreach (var name in new[] { "imported0", "imported1" })
        {
            var user = (Guid)(await env.Identity.Sql("SELECT id FROM iam.users WHERE email=@email", ("email", name + "@example.test")))!;
            Assert.True(audit.Contains(name, StringComparison.OrdinalIgnoreCase) ||
                audit.Contains(user.ToString(), StringComparison.OrdinalIgnoreCase),
                $"Audit records must identify {name} or its user ID.");
        }
        Assert.True(audit.Contains("WAREHOUSE_STAFF", StringComparison.OrdinalIgnoreCase) ||
            audit.Contains(env.StaffRole.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Export_accepts_exact_row_limit_and_writes_an_audit_record()
    {
        await using var env = await ContractEnvironment.Start(postgres);
        using var browser = await env.Login();
        await env.Identity.Sql("""
            INSERT INTO audit.audit_events (id,occurred_at,action,target_type,succeeded,trace_id)
            SELECT uuidv7(),now(),'AT_EXPORT_LIMIT','USER',true,'limit-case' FROM generate_series(1,10000)
            """);
        using var response = await browser.Get("/audit-events/export?action=AT_EXPORT_LIMIT");
        Assert.Equal(200, (int)response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        var csv = await response.Content.ReadAsStringAsync();
        Assert.Equal(10001, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Equal(1L, await env.Identity.Sql("SELECT count(*) FROM audit.audit_events WHERE action='AUDIT_EXPORTED'"));
    }
}
