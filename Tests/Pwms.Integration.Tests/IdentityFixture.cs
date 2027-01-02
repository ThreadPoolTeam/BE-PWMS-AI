using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Pwms.Integration.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18")
        .WithUsername("test").WithPassword(Guid.NewGuid().ToString("N")).Build();

    public Task InitializeAsync() => _postgres.StartAsync();
    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    internal async Task<IdentityFixture> IsolatedApi(SignInProtection? protection = null)
    {
        var name = "test_" + Guid.NewGuid().ToString("N");
        await using (var source = NpgsqlDataSource.Create(_postgres.GetConnectionString()))
        await using (var command = source.CreateCommand($"CREATE DATABASE {name}"))
            await command.ExecuteNonQueryAsync();

        var connection = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = name };
        var fixture = new IdentityFixture(connection.ConnectionString) { Protection = protection ?? new(TwoStep: false, TurnstileSecret: null) };
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Pwms.slnx"))) root = root.Parent!;
        foreach (var script in Directory.GetFiles(Path.Combine(root.FullName, "docs", "database-schema"), "*.sql",
                     SearchOption.AllDirectories).OrderBy(Path.GetFileName))
            await fixture.Sql(await File.ReadAllTextAsync(script));

        return fixture;
    }
}

internal sealed class IdentityFixture(string connection) : IAsyncDisposable
{
    private readonly NpgsqlDataSource _database = NpgsqlDataSource.Create(connection);
    private readonly string _avatars = Path.Combine(Path.GetTempPath(), "pwms-avatar-" + Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program>? _factory;
    public IdentityTestClock Clock { get; } = new();
    public MailCapture Mail { get; } = new();

    // Off unless a test is about them, so that the other tests can sign in with a password alone.
    public SignInProtection Protection { get; init; } = new(TwoStep: false, TurnstileSecret: null);
    public TurnstileStub Turnstile { get; } = new();

    public WebApplicationFactory<Program> Factory => _factory ??= new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
    {
        host.UseEnvironment("Testing");
        host.UseSetting("ConnectionStrings:pwms", connection);
        host.ConfigureAppConfiguration((_, config) => ConfigureTest(config, connection, _avatars));
        host.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.RemoveAll<IIdentityMailSender>();
            services.AddSingleton<IIdentityMailSender>(Mail);
            services.RemoveAll<SignInProtection>();
            services.AddSingleton(Protection);
            services.AddHttpClient(Authentication.Infrastructure.Turnstile.ClientName).ConfigurePrimaryHttpMessageHandler(() => Turnstile);
        });
    });

    internal static void ConfigureTest(IConfigurationBuilder configuration, string database, string? avatars = null)
    {
        foreach (var source in configuration.Sources.OfType<JsonConfigurationSource>()
                     .Where(s => Path.GetFileName(s.Path) == "secrets.json").ToArray())
            configuration.Sources.Remove(source);

        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:pwms"] = database,
            ["Smtp:Host"] = string.Empty,
            ["Smtp:Port"] = "1025",
            ["Smtp:From"] = string.Empty,
            ["Smtp:Username"] = string.Empty,
            ["Smtp:Password"] = string.Empty,
            ["Smtp:LoginUrl"] = "https://localhost/login",
            ["Smtp:AllowPlaintext"] = "false",
            ["AvatarStorage:Path"] = avatars,
            ["Security:TwoStepLogin"] = "true",
            ["Security:TurnstileSecretKey"] = "test-secret",
            ["Security:DataProtectionKeysPath"] = Path.Combine(avatars ?? Path.GetTempPath(), "pwms-test-keys"),
        });
    }

    public TestBrowser Browser() => new(Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
        AllowAutoRedirect = false,
    }));

    public async Task<Guid> SeedUser(string name, string roleCode, string? password = null,
        bool active = true, bool confirmed = true, bool activated = true)
    {
        var id = Guid.CreateVersion7();
        var user = new User
        {
            Id = id, EmployeeCode = name, NormalizedEmployeeCode = name.ToUpperInvariant(),
            FullName = name, Department = "Kho"
        };
        var hash = activated ? new PasswordHasher<User>().HashPassword(user, password ?? TestBrowser.Password) : string.Empty;
        await Sql("""
            INSERT INTO iam.users (id,email,normalized_email,email_confirmed,
                employee_code,normalized_employee_code,full_name,department,password_hash,is_active,
                activated_at,version,created_at,updated_at)
                VALUES (@id,@email,upper(@email),@confirmed,@name,upper(@name),@name,
                    'Kho',@hash,@active,CASE WHEN @activated THEN now() END,1,now(),now());
            INSERT INTO iam.user_roles SELECT @id,id FROM iam.roles WHERE code=@role;
            """, ("id", id), ("name", name), ("email", name + "@example.test"), ("confirmed", confirmed),
            ("hash", hash), ("active", active), ("activated", activated), ("role", roleCode));
        return id;
    }

    public async Task<Guid> RoleId(string code) =>
        (Guid)(await Sql("SELECT id FROM iam.roles WHERE code=@code", ("code", code)))!;

    public async Task<object?> Sql(string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = _database.CreateCommand(sql);
        foreach (var item in parameters) command.Parameters.AddWithValue(item.Name, item.Value);
        return await command.ExecuteScalarAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        await _database.DisposeAsync();
        if (Directory.Exists(_avatars)) Directory.Delete(_avatars, recursive: true);
    }
}

internal sealed class IdentityTestClock : TimeProvider
{
    private long _offset;
    public override DateTimeOffset GetUtcNow() => System.GetUtcNow().AddTicks(Interlocked.Read(ref _offset));
    public void Advance(TimeSpan duration) => Interlocked.Add(ref _offset, duration.Ticks);
}

internal sealed class MailCapture : IIdentityMailSender
{
    private readonly ConcurrentQueue<IdentityMail> _messages = new();
    public bool IsConfigured { get; set; } = true;
    public string LoginUrl => "https://localhost/login";

    public Func<IdentityMail, CancellationToken, Task>? BeforeSend { get; set; }

    public async Task Send(IdentityMail message, CancellationToken ct)
    {
        if (BeforeSend is { } intercept) await intercept(message, ct);
        _messages.Enqueue(message);

    }

    public int Count(string subject) => _messages.Count(m => m.Subject.Contains(subject, StringComparison.Ordinal));

    public async Task<string> WaitFor(string email, string subject, int occurrence = 1, TimeSpan? timeout = null)
    {
        using var wait = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(25));
        while (!wait.IsCancellationRequested)
        {
            var match = _messages.Where(m => m.Email == email && m.Subject.Contains(subject, StringComparison.Ordinal))
                .Skip(occurrence - 1).FirstOrDefault();
            if (match is not null) return match.Body;
            await Task.Delay(100, wait.Token);
        }
        throw new TimeoutException("Test email did not arrive.");
    }
}

internal sealed class TurnstileStub : HttpMessageHandler
{
    public const string GoodToken = "good-token";
    public bool IsDown { get; set; }
    public int Calls;

    // The factory disposes handlers, while the test keeps using this one.
    protected override void Dispose(bool disposing) { }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Calls);
        if (IsDown) throw new HttpRequestException("Turnstile is unreachable.");
        var accepted = (await request.Content!.ReadAsStringAsync(cancellationToken)).Contains("response=" + GoodToken, StringComparison.Ordinal);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new Dictionary<string, object> { ["success"] = accepted, ["error-codes"] = Array.Empty<string>() })
        };
    }
}

internal sealed class TestBrowser(HttpClient client) : IDisposable
{
    public const string Password = "Example-Password320";
    public const string AccessCookie = "__Host-pwms";
    public const string RefreshCookie = "__Secure-pwms-refresh";
    private readonly CookieContainer _cookies = new();

    public string Cookie(string name) => _cookies.GetCookies(new Uri("https://localhost/api/v1/auth/refresh"))[name]?.Value ?? "";

    public void Cookie(string name, string value, string path) =>
        _cookies.Add(new Uri("https://localhost"), new Cookie(name, value, path) { Secure = true });

    public void CopyFrom(TestBrowser source)
    {
        foreach (Cookie cookie in source._cookies.GetCookies(new Uri("https://localhost/api/v1/auth/refresh")))
            Cookie(cookie.Name, cookie.Value, cookie.Path);
    }

    public Task<HttpResponseMessage> Get(string path) => Request(HttpMethod.Get, path);

    public async Task<string> Csrf()
    {
        var response = await Get("/auth/antiforgery");
        response.EnsureSuccessStatusCode();
        return (await Json(response)).GetProperty("requestToken").GetString()!;
    }

    public Task<HttpResponseMessage> Login(string name, string password = Password) =>
        Write(HttpMethod.Post, "/auth/login", new { email = name.Contains('@') ? name : name + "@example.test", password });

    public Task<HttpResponseMessage> Activate(string mail, string password) => Write(HttpMethod.Post, "/auth/reset-password",
        new { resetToken = ActivationToken(mail), newPassword = password, confirmPassword = password });

    /// <summary>The code in a mail: 8 characters to reset a password or sign in, 6 digits to verify an address.</summary>
    public static string MailedCode(string mail) => Regex.Match(mail, @"\b(?:[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}|[0-9]{6})\b").Value;

    public static string ActivationToken(string mail) =>
        Regex.Match(mail, "https://localhost/login#activation=([0-9a-f]{64})").Groups[1].Value;

    public async Task<HttpResponseMessage> Write(HttpMethod method, string path, object? body = null, string? csrf = null) =>
        await Request(method, path, body is null ? null : JsonContent.Create(body), csrf ?? await Csrf());

    public async Task<HttpResponseMessage> Request(HttpMethod method, string path, HttpContent? content = null,
        string? csrf = null, string? accept = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(client.BaseAddress!, "/api/v1" + path)) { Content = content };
        var cookies = _cookies.GetCookieHeader(request.RequestUri!);
        if (cookies.Length > 0) request.Headers.Add("Cookie", cookies);
        if (csrf is not null) request.Headers.Add("X-CSRF-TOKEN", csrf);
        if (accept is not null) request.Headers.Add("Accept", accept);
        var response = await client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var values))
            foreach (var cookie in values) _cookies.SetCookies(request.RequestUri!, cookie);
        return response;
    }

    public static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync());

    public static async Task Code(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        var json = await Json(response);
        Assert.Equal(code, json.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("traceId").GetString()));
        Assert.Equal(JsonValueKind.Object, json.GetProperty("errors").ValueKind);
    }

    public void Dispose() => client.Dispose();
}
