using System.Net;
using Authentication.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Pwms.Integration.Tests;

public sealed class IdentityReviewRiskTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task R01_password_verification_does_not_serialize_simultaneous_logins_on_the_account_row()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("staff", "WAREHOUSE_STAFF");
        using var hasher = new CoordinatedHasher();
        using var factory = api.Factory.WithWebHostBuilder(host => host.ConfigureServices(services =>
        {
            services.RemoveAll<IPasswordHasher<User>>();
            services.AddSingleton<IPasswordHasher<User>>(hasher);
        }));
        var options = new WebApplicationFactoryClientOptions
            { HandleCookies = false, BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false };
        using var first = new TestBrowser(factory.CreateClient(options));
        using var second = new TestBrowser(factory.CreateClient(options));

        var results = await Task.WhenAll(Task.Run(() => first.Login("staff")), Task.Run(() => second.Login("staff")));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.True(hasher.ReachedTogether == 2);
    }

    [Fact]
    public async Task R02_operator_cannot_reset_an_account_with_a_suspended_higher_permission()
    {
        await using var api = await postgres.IsolatedApi();
        await api.SeedUser("root-admin", "SYSTEM_ADMIN");
        var staff = await api.SeedUser("staff", "WAREHOUSE_STAFF");
        await api.SeedUser("operator", "OPERATIONS_STAFF");
        await api.Sql("""
            INSERT INTO iam.roles (code,name,normalized_name,is_system,is_active,version)
            VALUES ('PAUSED','Paused','PAUSED',false,false,1);
            INSERT INTO iam.role_permissions
                SELECT r.id,p.id FROM iam.roles r CROSS JOIN iam.permissions p
                WHERE (r.code='PAUSED' AND p.code='CONFIG_MANAGE') OR (r.code='OPERATIONS_STAFF' AND p.code='USER_MANAGE');
            INSERT INTO iam.user_roles SELECT @user,id FROM iam.roles WHERE code='PAUSED';
            """, ("user", staff));

        using var browser = api.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.Login("operator")).StatusCode);
        await TestBrowser.Code(await browser.Write(HttpMethod.Post, $"/users/{staff}/revoke-sessions",
            new { version = 1, reason = "Xác minh tài khoản" }), 403, "FORBIDDEN");
    }

    [Fact]
    public async Task R03_expired_recovery_payload_is_redacted_even_without_smtp()
    {
        await using var api = await postgres.IsolatedApi();
        api.Mail.IsConfigured = false;
        await api.Sql("""
            INSERT INTO infra.outbox (event_id,destination,event_type,state,payload,attempts,next_attempt_at,created_at)
                VALUES (uuidv7(),'MAIL','PASSWORD_RESET_REQUESTED','PENDING',
                    '{"email":"old@example.test","emailKey":"identifier","ip":"192.0.2.10","traceId":"test"}',0,now(),
                    now()-interval '2 hours');
            """);
        using var browser = api.Browser();
        Assert.NotEmpty(await browser.Csrf());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while ((long)(await api.Sql("""
            SELECT count(*) FROM infra.outbox WHERE state='DEAD' AND payload = '{"traceId":"test"}'::jsonb
            """))! == 0)
            await Task.Delay(100, timeout.Token);
    }

    private sealed class CoordinatedHasher : IPasswordHasher<User>, IDisposable
    {
        private readonly PasswordHasher<User> _identity = new();
        private readonly CountdownEvent _verifying = new(2);
        private int _reachedTogether;
        public int ReachedTogether => _reachedTogether;

        public string HashPassword(User user, string password) => _identity.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(User user, string hashedPassword, string providedPassword)
        {
            _verifying.Signal();
            if (_verifying.Wait(TimeSpan.FromSeconds(3))) Interlocked.Increment(ref _reachedTogether);
            return _identity.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }

        public void Dispose() => _verifying.Dispose();
    }
}
