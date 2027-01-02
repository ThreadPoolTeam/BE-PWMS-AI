using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Authentication.Application;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Pwms.Integration.Tests.Contract;

internal sealed partial class ContractEnvironment : IAsyncDisposable
{
    private readonly WebApplicationFactory<Program> _factory;
    private int _clients;

    private ContractEnvironment(IdentityFixture identity)
    {
        Identity = identity;
        _factory = identity.Factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            services.AddSingleton<IStartupFilter, TestConnection>();
        }));
    }

    public IdentityFixture Identity { get; }
    public IServiceProvider Services => _factory.Services;
    public Guid AdminId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid StaffRole { get; private set; }
    public Guid RoleId { get; private set; }
    public Guid PermissionId { get; private set; }
    public Guid ImportId { get; } = Guid.NewGuid();
    public Guid AuditId { get; } = Guid.NewGuid();
    public const string Spreadsheet = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+pkR0AAAAASUVORK5CYII=");

    public static async Task<ContractEnvironment> Start(PostgresFixture postgres, SignInProtection? protection = null)
    {
        var scope = new ContractEnvironment(await postgres.IsolatedApi(protection));
        try
        {
            scope.AdminId = await scope.Identity.SeedUser("contractadmin", "SYSTEM_ADMIN");
            scope.UserId = await scope.Identity.SeedUser("contractstaff", "WAREHOUSE_STAFF");
            scope.StaffRole = await scope.Identity.RoleId("WAREHOUSE_STAFF");
            scope.RoleId = (Guid)(await scope.Identity.Sql("""
                INSERT INTO iam.roles (code,name,normalized_name,is_system,is_active,version)
                VALUES ('CONTRACT_ROLE','Vai trò kiểm thử','VAI TRÒ KIỂM THỬ',false,true,1) RETURNING id
                """))!;
            scope.PermissionId = (Guid)(await scope.Identity.Sql("SELECT id FROM iam.permissions WHERE code='AUDIT_VIEW'"))!;
            await scope.Identity.Sql("""
                INSERT INTO iam.user_imports (id,created_by,total,created_at) VALUES (@import,@admin,1,now());
                INSERT INTO iam.account_invitations (user_id,import_id,delivery_id,status,attempts,queued_at)
                    VALUES (@user,@import,uuidv7(),'PENDING',0,now());
                INSERT INTO audit.audit_events (id,occurred_at,action,target_type,succeeded,trace_id)
                    VALUES (@audit,now(),'CONTRACT_CHECK','USER',true,'contract-trace');
                """, ("import", scope.ImportId), ("admin", scope.AdminId), ("user", scope.UserId), ("audit", scope.AuditId));
            return scope;
        }
        catch
        {
            await scope.DisposeAsync();
            throw;
        }
    }

    /// <summary>Adds a settings revision directly, so tests can use values below the allowed minimum.</summary>
    public Task SetPolicy(object changes) => Identity.Sql("""
        INSERT INTO iam.settings (key,version,value_json,reason,changed_at)
        SELECT key,version+1,value_json||@changes::jsonb,'test',now() FROM iam.settings ORDER BY version DESC LIMIT 1
        """, ("changes", System.Text.Json.JsonSerializer.Serialize(changes)));

    public TestBrowser Browser(string? ip = null)
    {
        var http = Client();
        var number = Interlocked.Increment(ref _clients);
        http.DefaultRequestHeaders.Add("X-Contract-Remote-Address", ip ?? $"192.0.{number / 256}.{number % 256}");
        return new TestBrowser(http);
    }

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
        AllowAutoRedirect = false
    });

    public async Task<HttpResponseMessage> Request(TestBrowser browser, HttpMethod method, string path,
        string header, string value, string? csrf)
    {
        using var client = Client();
        using var request = new HttpRequestMessage(method, "/api/v1" + path);
        request.Headers.TryAddWithoutValidation(header, value);
        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-TOKEN", csrf);
            request.Headers.Add("Cookie", "__Host-pwms-csrf=" + browser.Cookie("__Host-pwms-csrf"));
        }
        return await client.SendAsync(request);
    }

    public async Task<TestBrowser> Login(string actor = "contractadmin", string? ip = null)
    {
        var browser = Browser(ip);
        try
        {
            using var response = await browser.Login(actor);
            await ContractAssert.Success(response, 200);
            return browser;
        }
        catch
        {
            browser.Dispose();
            throw;
        }
    }

    public async Task<TestBrowser> LoginUnverified(string actor)
    {
        await Identity.SeedUser(actor, "SYSTEM_ADMIN", confirmed: false);
        return await Login(actor);
    }

    public string Path(ContractRoute route, string? id = null) => route.Path.Replace("{revision}", id ?? "1")
        .Replace("{id}", id ?? (route.Path.Split('/')[1] switch
        {
            "roles" => RoleId,
            "audit-events" => AuditId,
            "users" when route.Path.StartsWith("/users/imports/") => ImportId,
            "profile" => Guid.Empty,
            _ => UserId
        }).ToString());

    public async Task<HttpResponseMessage> Send(TestBrowser browser, ContractRoute route, string? path = null,
        JsonObject? body = null, bool withCsrf = true)
    {
        var csrf = route.Writes && withCsrf ? await browser.Csrf() : null;
        var content = route.Body switch
        {
            BodyKind.Json => System.Net.Http.Json.JsonContent.Create(body ?? Json(route)),
            BodyKind.File when route.Path == "/users/import" => Workbook(),
            BodyKind.File => Upload(Png, "avatar.png", "image/png"),
            _ => null as HttpContent
        };
        return await browser.Request(new HttpMethod(route.Method), path ?? Path(route), content, csrf);
    }

    public static MultipartFormDataContent Upload(byte[] bytes, string name, string mediaType, string field = "file")
    {
        var multipart = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        multipart.Add(content, field, name);
        return multipart;
    }

    public static MultipartFormDataContent Workbook(int rows = 1, bool invalid = false, bool blankTail = false)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Người dùng");
        var headers = new[] { "Mã nhân viên", "Họ tên", "Email", "Số điện thoại", "Bộ phận", "Vai trò" };
        for (var column = 0; column < headers.Length; column++) sheet.Cell(1, column + 1).Value = headers[column];
        for (var index = 0; index < rows; index++)
        {
            var values = new[] { $"{index:D4}", "Nguyễn Văn An", $"imported{index}@example.test",
                $"09000{10000 + index}", "Kho", invalid ? "UNKNOWN_ROLE" : "WAREHOUSE_STAFF;WAREHOUSE_STAFF" };
            for (var column = 0; column < values.Length; column++) sheet.Cell(index + 2, column + 1).Value = values[column];
        }
        if (blankTail) sheet.Cell(rows + 2, 1).Value = "  ";
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return Upload(stream.ToArray(), "users.xlsx", Spreadsheet);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await Identity.DisposeAsync();
    }

    private sealed class TestConnection : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, continuation) =>
            {
                if (IPAddress.TryParse(context.Request.Headers["X-Contract-Remote-Address"], out var address))
                    context.Connection.RemoteIpAddress = address;
                await continuation();
            });
            next(app);
        };
    }
}
