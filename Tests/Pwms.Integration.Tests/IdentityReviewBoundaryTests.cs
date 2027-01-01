using System.Net;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace Pwms.Integration.Tests;

public sealed class IdentityReviewBoundaryTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData("/audit-events")]
    [InlineData("/audit-events/export")]
    public async Task L01_audit_rejects_a_default_range_that_would_underflow(string route)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        await TestBrowser.Code(await admin.Get(route + "?to=0001-01-15T00:00:00Z"), 422, "AUDIT_DATE_RANGE");
    }

    [Fact]
    public async Task L02_reset_normalizes_padded_email_and_token_but_preserves_password_spaces()
    {
        await using var api = await postgres.IsolatedApi();
        var owner = await api.SeedUser("staff", "WAREHOUSE_STAFF");
        var email = new string('a', 64) + "@" + new string('b', 63) + "." + new string('c', 63) + "." + new string('d', 61);
        Assert.Equal(254, email.Length);
        await api.Sql("UPDATE iam.users SET email=@email, normalized_email=upper(@email) WHERE id=@id", ("email", email), ("id", owner));
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.NoContent,
            (await browser.Write(HttpMethod.Post, "/auth/forgot-password", new { email = $" {email} " })).StatusCode);
        var otp = Regex.Match(await api.Mail.WaitFor(email, "Mã đặt lại"), @"\b[0-9]{6}\b").Value;
        var verification = await browser.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email = $" {email} ", otp });
        Assert.Equal(HttpStatusCode.OK, verification.StatusCode);
        var secret = (await TestBrowser.Json(verification)).GetProperty("resetToken").GetString();
        const string password = "  Warehouse-Password2027  ";
        Assert.Equal(HttpStatusCode.NoContent, (await browser.Write(HttpMethod.Post, "/auth/reset-password",
            new { resetToken = $" {secret} ", newPassword = password, confirmPassword = password })).StatusCode);
        await TestBrowser.Code(await browser.Login(email, password.Trim()), 401, "INVALID_CREDENTIALS");
        Assert.Equal(HttpStatusCode.OK, (await browser.Login($" {email} ", password)).StatusCode);
    }

    [Fact]
    public async Task L03_whitespace_rows_do_not_count_against_the_500_account_limit()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        using var template = new MemoryStream(await (await browser.Get("/users/import-template")).Content.ReadAsByteArrayAsync());
        using var book = new XLWorkbook(template);
        var sheet = book.Worksheet(1);
        for (var i = 1; i <= 500; i++)
            AddRow(i);
        sheet.Cell(502, 1).Value = "  ";
        var csrf = await browser.Csrf();
        using var firstUpload = new MemoryStream();
        var permitted = await browser.Request(HttpMethod.Post, "/users/import", Upload(firstUpload), csrf);
        Assert.Equal(HttpStatusCode.OK, permitted.StatusCode);
        Assert.Equal(500, (await TestBrowser.Json(permitted)).GetProperty("total").GetInt32());

        AddRow(501);
        using var secondUpload = new MemoryStream();
        await TestBrowser.Code(await browser.Request(HttpMethod.Post, "/users/import", Upload(secondUpload), csrf),
            422, "INVALID_SPREADSHEET");

        void AddRow(int index)
        {
            string[] fields = [$"NV{index}", $"Nhân viên {Letters(index)}", $"person{index}@example.test", "", "Kho", "WAREHOUSE_STAFF"];
            for (var column = 1; column <= fields.Length; column++)
                sheet.Cell(index + 1, column).Value = fields[column - 1];
        }

        // A person's name has no digits, so the row number is spelled in letters: 1 is A, 27 is AA.
        static string Letters(int index)
        {
            var name = "";
            for (; index > 0; index = (index - 1) / 26)
                name = (char)('A' + (index - 1) % 26) + name;
            return name;
        }

        MultipartFormDataContent Upload(MemoryStream buffer)
        {

            book.SaveAs(buffer);
            var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(buffer.ToArray()), "file", "bulk.xlsx");
            return form;
        }
    }

    [Theory]
    [InlineData("UPDATE iam.settings SET reason='malformed data'")]
    [InlineData("DELETE FROM iam.settings")]
    [InlineData("TRUNCATE iam.settings")]
    public async Task L04_setting_revisions_cannot_be_mutated_at_the_database(string statement)
    {
        await using var api = await postgres.IsolatedApi();
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => api.Sql(statement));
        Assert.Equal(1L, await api.Sql("SELECT count(*) FROM iam.settings"));
    }

    [Fact]
    public async Task L04_restoring_a_revision_revalidates_the_security_policy()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        await api.Sql("""
            INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
                SELECT key,2,jsonb_set(value_json,'{passwordMinLength}','8'),'old',now() FROM iam.settings WHERE version=1;
            INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
                SELECT key,3,value_json,'current',now() FROM iam.settings WHERE version=1;
            """);
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        await TestBrowser.Code(await admin.Write(HttpMethod.Post, "/security-settings/revisions/2/restore",
            new { version = 3, reason = "Kiểm tra phiên bản trước" }), 422, "VALIDATION_FAILED");
        Assert.Equal(3L, await api.Sql("SELECT count(*) FROM iam.settings"));
    }
}
