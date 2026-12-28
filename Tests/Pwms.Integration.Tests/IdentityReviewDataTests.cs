using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Pwms.Integration.Tests;

public sealed class IdentityReviewDataTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task T08_host_logging_drops_sensitive_database_exception_messages()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        const string privateMarker = "hidden-data@example.test marker";
        await api.Sql("""
            CREATE FUNCTION iam.reject_user_write() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'hidden-data@example.test marker'
                    USING ERRCODE = '23514', CONSTRAINT = 'test_constraint';
            END $$;
            CREATE TRIGGER reject_user_write BEFORE UPDATE ON iam.users
                 FOR EACH ROW WHEN (OLD.phone_number IS DISTINCT FROM NEW.phone_number)
                 EXECUTE FUNCTION iam.reject_user_write();
            """);
        using var captured = new HostLogCapture();
        using var factory = api.Factory.WithWebHostBuilder(host => host.ConfigureLogging(log => log.AddProvider(captured)));
        using var browser = new TestBrowser(factory.CreateClient(new WebApplicationFactoryClientOptions
            { HandleCookies = false, BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false }));
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("admin")).StatusCode);
        var response = await browser.Write(HttpMethod.Put, "/profile", new { version = 1, phoneNumber = "0900123456" });
        await TestBrowser.Code(response, 500, "INTERNAL_ERROR");
        var containsSensitiveMessage = captured.Events.Any(x => x.Contains(privateMarker, StringComparison.Ordinal));
        Assert.False(containsSensitiveMessage);
        Assert.Contains(captured.Events, x => x.Contains("23514", StringComparison.Ordinal) &&
                                             x.Contains("test_constraint", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml")]
    [InlineData("application/vnd.ms-excel.sheet.macroEnabled.main+xml")]
    public async Task T09_renamed_workbook_types_are_rejected(string contentType)
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        var bytes = await (await admin.Get("/users/import-template")).Content.ReadAsByteArrayAsync();
        var file = ChangeEntry(WithValidUser(bytes), "[Content_Types].xml", xml =>
        {
            var root = xml.Root!;
            root.Elements().SingleOrDefault(e => (string?)e.Attribute("PartName") == "/xl/workbook.xml")?.Remove();
            root.Add(new XElement(root.Name.Namespace + "Override", new XAttribute("PartName", "/xl/workbook.xml"),
                new XAttribute("ContentType", contentType)));
        });
        await TestBrowser.Code(await admin.Request(HttpMethod.Post, "/users/import", file, await admin.Csrf()),
            422, "INVALID_SPREADSHEET");
    }

    [Fact]
    public async Task T09_invalid_cell_type_is_a_validation_error()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        var bytes = await (await admin.Get("/users/import-template")).Content.ReadAsByteArrayAsync();
        var file = ChangeEntry(bytes, "xl/worksheets/sheet1.xml", xml =>
            xml.Descendants().First(e => e.Name.LocalName == "c").SetAttributeValue("t", "invalidCellType"));
        await TestBrowser.Code(await admin.Request(HttpMethod.Post, "/users/import", file, await admin.Csrf()),
            422, "INVALID_SPREADSHEET");
    }

    [Fact]
    public async Task T11_user_update_audit_lists_changed_fields_and_masks_contact_details()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("admin", "SYSTEM_ADMIN");
        var id = await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var admin = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await admin.Login("admin")).StatusCode);
        var payload = new { version = 1, email = "private.user@example.test", employeeCode = "staff",
            fullName = "staff", department = "Kho", phoneNumber = "0900991855", reason = "Đổi email" };
        Assert.Equal(HttpStatusCode.OK, (await admin.Write(HttpMethod.Put, $"/users/{id}", payload)).StatusCode);
        var change = (string)(await api.Sql("SELECT (after_json->'change')::text FROM audit.audit_events WHERE action='USER_UPDATED'"))!;
        Assert.Contains("phoneNumber", change);
        Assert.Contains("email", change);
        Assert.DoesNotContain(payload.email, change);
        Assert.DoesNotContain(payload.phoneNumber, change);
        Assert.Contains("1855", change);
    }

    [Theory]
    [InlineData("emailKey", "ix_outbox_mail_reset_email_time")]
    [InlineData("ip", "ix_outbox_mail_reset_ip_time")]
    [InlineData("userId", "ix_outbox_mail_verification_user_time")]
    public async Task T12_postgres_can_use_the_focused_outbox_index_for_each_rate_lookup(string field, string index)
    {
        await using var api = await postgres.IsolatedApi();
        var eventType = field == "userId" ? "EMAIL_VERIFICATION_REQUESTED" : "PASSWORD_RESET_REQUESTED";
        var sql = $"""
            SET enable_seqscan = off;
            EXPLAIN (FORMAT JSON)
                SELECT count(*) FROM infra.outbox
                WHERE destination='MAIL' AND event_type='{eventType}'
                    AND payload->>'{field}' = 'test-key' AND created_at > now() - interval '1 minute';
            """;
        var plan = (string)(await api.Sql(sql))!;
        Assert.Contains(index, plan);
    }

    private static byte[] WithValidUser(byte[] template)
    {
        using var input = new MemoryStream(template);
        using var workbook = new ClosedXML.Excel.XLWorkbook(input);
        var sheet = workbook.Worksheet(1);
        string[] row = ["0001", "Nhân viên", "person", "person@example.test", "0900123456", "Kho", "WAREHOUSE_STAFF"];
        for (var i = 0; i < row.Length; i++) sheet.Cell(2, i + 1).Value = row[i];
        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }

    private static MultipartFormDataContent ChangeEntry(byte[] original, string name, Action<XDocument> edit)
    {
        using var stream = new MemoryStream();
        stream.Write(original);
        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry(name)!;
            XDocument document;
            using (var input = entry.Open()) document = XDocument.Load(input);
            edit(document);
            entry.Delete();
            using var output = archive.CreateEntry(name).Open();
            document.Save(output);
        }

        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(stream.ToArray()), "file", "changed.xlsx");
        return form;
    }

    private sealed class HostLogCapture : ILoggerProvider
    {
        public ConcurrentQueue<string> Events { get; } = new();
        public void Dispose() { }
        public ILogger CreateLogger(string categoryName) => new Capture(Events);

        private sealed class Capture(ConcurrentQueue<string> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> format) =>
                entries.Enqueue(format(state, exception) + exception?.Message);
        }
    }
}
