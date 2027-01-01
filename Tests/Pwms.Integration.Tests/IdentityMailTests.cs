using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace Pwms.Integration.Tests;

public sealed class IdentityMailTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Account_link_sets_the_first_password_and_forgot_password_uses_a_single_use_code()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var admin = api.Browser();
        using var staff = api.Browser();
        using var anonymous = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        var role = await api.RoleId("WAREHOUSE_STAFF");
        const string email = "staff@example.test";
        var created = await admin.Write(HttpMethod.Post, "/users", new
        {
            email, employeeCode = "0001", fullName = "Nhân viên kho",
            department = "Kho", roleIds = new[] { role }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False((await TestBrowser.Json(created)).TryGetProperty("temporaryPassword", out _));

        var invite = await api.Mail.WaitFor(email, "đã được tạo");
        var activation = TestBrowser.ActivationToken(invite);
        Assert.Equal(64, activation.Length);
        await TestBrowser.Code(await staff.Login(email), 401, "INVALID_CREDENTIALS");
        await IdentityLiveRegressionTests.AssertPasswordErrors(await staff.Write(HttpMethod.Post, "/auth/reset-password",
            new { resetToken = activation, newPassword = "Ngan7", confirmPassword = "Khac7" }), 10, "Ngan7", "Khac7");

        const string firstPassword = "NewExamplePassword123";
        Assert.Equal(HttpStatusCode.NoContent, (await staff.Activate(invite, firstPassword)).StatusCode);
        await TestBrowser.Code(await staff.Activate(invite, "AnotherPassword456"), 422, "INVALID_RESET_TOKEN");
        var login = await staff.Login(" STAFF@example.test ", firstPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True((await TestBrowser.Json(login)).GetProperty("emailConfirmed").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await staff.Get("/profile/sessions")).StatusCode);
        Assert.Equal(0, api.Mail.Count("Mã xác thực email"));
        Assert.Equal(0L, await api.Sql("""
            SELECT count(*) FROM infra.outbox WHERE payload::text LIKE '%' || @secret || '%'
            """, ("secret", activation)));

        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.Write(HttpMethod.Post, "/auth/forgot-password", new { email })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.Write(HttpMethod.Post, "/auth/forgot-password",
            new { email = "unknown@example.test" })).StatusCode);
        var resetOtp = Otp(await api.Mail.WaitFor(email, "Mã đặt lại"));
        var reset = await anonymous.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp = resetOtp });
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.True(reset.Headers.CacheControl!.NoStore);
        var resetToken = (await TestBrowser.Json(reset)).GetProperty("resetToken").GetString();
        Assert.Equal(64, resetToken!.Length);
        await TestBrowser.Code(await anonymous.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp",
            new { email, otp = resetOtp }), 422, "OTP_INVALID_OR_EXPIRED");

        const string tooShort = "Ngan7";
        const string mismatch = "DoNotEchoThis2027";
        var invalidPassword = await anonymous.Write(HttpMethod.Post, "/auth/reset-password",
            new { resetToken, newPassword = tooShort, confirmPassword = mismatch });
        await IdentityLiveRegressionTests.AssertPasswordErrors(invalidPassword, 10, tooShort, mismatch);

        const string replacement = "ReplacementPass703";
        var request = new { resetToken, newPassword = replacement, confirmPassword = replacement };
        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.Write(HttpMethod.Post, "/auth/reset-password", request)).StatusCode);
        await TestBrowser.Code(await anonymous.Write(HttpMethod.Post, "/auth/reset-password", request), 422, "INVALID_RESET_TOKEN");
        await TestBrowser.Code(await staff.Get("/profile"), 401, "UNAUTHENTICATED");
        Assert.Equal(HttpStatusCode.OK, (await staff.Login("staff", replacement)).StatusCode);
        var stored = await api.Sql("SELECT count(*) FROM iam.email_otps WHERE protected_code=@code", ("code", resetOtp));
        Assert.Equal(0L, stored);
        Assert.Equal(0L, await api.Sql("""
            SELECT count(*) FROM infra.outbox WHERE payload::text LIKE '%' || @secret || '%'
            """, ("secret", resetToken!)));
    }

    [Fact]
    public async Task Account_without_a_password_expires_after_72_hours_and_cannot_use_forgot_password()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var admin = api.Browser();
        using var guest = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        const string email = "guest@example.test";
        var created = await admin.Write(HttpMethod.Post, "/users", new
        {
            email, employeeCode = "0002", fullName = "Nhân viên", department = "Kho",
            roleIds = new[] { await api.RoleId("WAREHOUSE_STAFF") }
        });
        var id = (await TestBrowser.Json(created)).GetProperty("id").GetGuid();
        var first = await api.Mail.WaitFor(email, "đã được tạo");
        Assert.Equal(HttpStatusCode.NoContent,
            (await guest.Write(HttpMethod.Post, "/auth/forgot-password", new { email })).StatusCode);
        await WaitForReset(api, "SKIPPED");
        Assert.Equal(0, api.Mail.Count("Mã đặt lại"));

        api.Clock.Advance(TimeSpan.FromHours(72));
        const string password = "NewExamplePassword123";
        await TestBrowser.Code(await guest.Activate(first, password), 422, "INVALID_RESET_TOKEN");
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Write(HttpMethod.Post, $"/users/{id}/resend-invitation",
            new { version = 1, reason = "Liên kết hết hạn" })).StatusCode);
        var second = await api.Mail.WaitFor(email, "đã được tạo", 2);
        Assert.Equal(HttpStatusCode.NoContent, (await guest.Activate(second, password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guest.Login(email, password)).StatusCode);
    }

    [Fact]
    public async Task Import_dry_run_checks_all_rows_and_real_import_sends_one_invitation_per_person()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        var template = await admin.Get("/users/import-template");
        Assert.Equal(HttpStatusCode.OK, template.StatusCode);
        var bytes = await template.Content.ReadAsByteArrayAsync();
        var csrf = await admin.Csrf();

        var failed = await admin.Request(HttpMethod.Post, "/users/import?dryRun=false", Workbook(bytes, bad: true), csrf);
        await TestBrowser.Code(failed, 422, "IMPORT_ROWS_INVALID");
        Assert.True((await TestBrowser.Json(failed)).GetProperty("errors").EnumerateObject().Count() > 1);
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.user_imports"));

        var dryRun = await admin.Request(HttpMethod.Post, "/users/import", Workbook(bytes), csrf);
        Assert.Equal(HttpStatusCode.OK, dryRun.StatusCode);
        Assert.Equal(2, (await TestBrowser.Json(dryRun)).GetProperty("total").GetInt32());
        Assert.Equal(0L, await api.Sql("SELECT count(*) FROM iam.account_invitations"));

        var send = await admin.Request(HttpMethod.Post, "/users/import?dryRun=false", Workbook(bytes), csrf);
        Assert.Equal(HttpStatusCode.Created, send.StatusCode);
        var id = (await TestBrowser.Json(send)).GetProperty("id").GetGuid();
        await api.Mail.WaitFor("first@example.test", "đã được tạo");
        await api.Mail.WaitFor("second@example.test", "đã được tạo");
        var status = await admin.Get($"/users/imports/{id}");
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.Equal(2, (await TestBrowser.Json(status)).GetProperty("total").GetInt32());
        Assert.Equal(2, api.Mail.Count("đã được tạo"));
        Assert.Equal(2L, await api.Sql("SELECT count(*) FROM audit.audit_events WHERE action='USER_IMPORTED' AND after_json ? 'roleIds'"));
        Assert.Equal("0001", await api.Sql("SELECT employee_code FROM iam.users WHERE email='first@example.test'"));
        Assert.Equal("+84900010000", await api.Sql("SELECT phone_number FROM iam.users WHERE email='first@example.test'"));
        await TestBrowser.Code(await admin.Request(HttpMethod.Post, "/users/import?dryRun=false", Workbook(bytes), csrf),
            422, "IMPORT_ROWS_INVALID");
    }

    [Fact]
    public async Task Concurrent_wrong_otps_invalidate_the_code_and_the_next_code_expires()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("person", "WAREHOUSE_STAFF");
        using var browser = api.Browser();
        const string email = "person@example.test";
        Assert.Equal(HttpStatusCode.NoContent,
            (await browser.Write(HttpMethod.Post, "/auth/forgot-password", new { email })).StatusCode);
        var otp = Otp(await api.Mail.WaitFor(email, "Mã đặt lại"));
        var csrf = await browser.Csrf();
        var invalid = otp == "AAAA-AAAA" ? "BBBB-BBBB" : "AAAA-AAAA";
        var attempts = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            browser.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp = invalid }, csrf)));
        foreach (var attempt in attempts) await TestBrowser.Code(attempt, 422, "OTP_INVALID_OR_EXPIRED");
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp }),
            422, "OTP_INVALID_OR_EXPIRED");
        Assert.Equal(5, await api.Sql("SELECT failed_attempts FROM iam.email_otps"));

        api.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.NoContent,
            (await browser.Write(HttpMethod.Post, "/auth/forgot-password", new { email })).StatusCode);
        otp = Otp(await api.Mail.WaitFor(email, "Mã đặt lại", 2));
        api.Clock.Advance(TimeSpan.FromMinutes(10));
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, "/auth/forgot-password/verify-otp", new { email, otp }),
            422, "OTP_INVALID_OR_EXPIRED");
    }

    private static MultipartFormDataContent Workbook(byte[] template, bool bad = false)
    {
        using var source = new MemoryStream(template);
        using var book = new XLWorkbook(source);
        var sheet = book.Worksheet(1);
        string[][] rows =
        [
            ["0001", "Người dùng Một", "first@example.test", "0900010000", "Kho", "WAREHOUSE_STAFF;WAREHOUSE_STAFF"],
            ["0002", "Người dùng Hai", "second@example.test", "0900020000", "Kho", "OPERATIONS_STAFF"]
        ];
        for (var i = 0; i < rows.Length; i++)
            for (var col = 0; col < rows[i].Length; col++)
                sheet.Cell(i + 2, col + 1).Value = rows[i][col];

        if (bad)
        {
            sheet.Cell(2, 2).FormulaA1 = "1+1";
            sheet.Cell(3, 6).Value = "NONEXISTENT";
        }
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(stream.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "File", "users.xlsx");
        return content;
    }

    private static async Task WaitForReset(IdentityFixture api, string state)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while ((long)(await api.Sql("SELECT count(*) FROM infra.outbox WHERE event_type='PASSWORD_RESET_REQUESTED' AND state=@state",
                   ("state", state)))! == 0)
            await Task.Delay(100, timeout.Token);
    }

    private static string Otp(string body) => TestBrowser.MailedCode(body);
}
