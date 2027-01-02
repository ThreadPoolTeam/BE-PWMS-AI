using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure;

internal sealed class LoginFailures(IdentityDbContext db) : ILoginFailures
{
    public Task<DateTimeOffset?> BlockedUntil(string kind, string key, DateTimeOffset now, CancellationToken ct)
    {
        var hash = Secrets.HashToken(key);
        return db.LoginFailures.AsNoTracking().Where(f => f.Kind == kind && f.KeyHash == hash && f.BlockedUntil > now)
            .Select(f => f.BlockedUntil).SingleOrDefaultAsync(ct);
    }

    public async Task<LoginFailure> Lock(string kind, string key, DateTimeOffset now, CancellationToken ct)
    {
        var hash = Secrets.HashToken(key);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO iam.login_failures (kind, key_hash, updated_at) VALUES ({kind}, {hash}, {now}) ON CONFLICT DO NOTHING
            """, ct);
        return await db.LoginFailures.FromSqlInterpolated($"""
            SELECT * FROM iam.login_failures WHERE kind = {kind} AND key_hash = {hash} FOR UPDATE
            """).SingleAsync(ct);
    }

    public Task<int> AccountsLockedSince(DateTimeOffset since, CancellationToken ct) =>
        db.Users.CountAsync(u => u.LastLockedAt > since, ct);
}
