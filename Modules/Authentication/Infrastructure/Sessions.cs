using Authentication.Application;
using Authentication.Application.Features.ListSessions;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure;

internal sealed class Sessions(IdentityDbContext db, IdentityQueries queries, TimeProvider clock) : IIdentitySessions
{
    public static readonly TimeSpan MaxAccessLifetime = TimeSpan.FromMinutes(5);

    public async Task<SessionIdentity?> Read(Guid userId, Guid sessionId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var identity = await (
            from session in db.Sessions.AsNoTracking()
            join user in db.Users.AsNoTracking() on session.UserId equals user.Id
            where session.Id == sessionId && user.Id == userId && user.IsActive &&

                  session.RevokedAt == null && session.ExpiresAt > now &&
                  db.RefreshTokens.Any(t => t.SessionId == session.Id && t.UsedAt == null && t.ExpiresAt > now)
            select new { user.FullName, user.EmailConfirmed }).SingleOrDefaultAsync(ct);
        return identity is null ? null : new SessionIdentity(userId, sessionId, identity.FullName,
            await queries.UserPermissions(userId, ct), identity.EmailConfirmed);
    }

    public UserSession Create(User user, OperationContext actor, SecurityPolicy policy, DateTimeOffset now)
    {
        var session = new UserSession
        {
            UserId = user.Id,
            CreatedAt = now,
            ExpiresAt = now.AddHours(policy.SessionMaxHours),
            Ip = actor.Ip,
            UserAgent = actor.UserAgent,
        };
        db.Sessions.Add(session);
        return session;
    }

    public (RefreshToken Token, SessionGrant Grant) Issue(User user, UserSession session,
        SecurityPolicy policy, DateTimeOffset now)
    {
        var secret = Secrets.Token();
        var idle = TimeSpan.FromMinutes(policy.SessionIdleMinutes);
        var refreshExpiry = Earlier(now + idle, session.ExpiresAt);

        // Clients refresh only after a 401, so time spent on a live access cookie is lost from the idle allowance.
        var accessExpiry = Earlier(Earlier(now + MaxAccessLifetime, now + idle / 2), refreshExpiry);
        var token = new RefreshToken { SessionId = session.Id, Hash = Secrets.HashToken(secret), ExpiresAt = refreshExpiry };
        db.RefreshTokens.Add(token);
        var grant = new SessionGrant(user.Id, session.Id, secret,
            accessExpiry, refreshExpiry, user.EmailConfirmed);
        return (token, grant);
    }

    public Task<int> Revoke(Guid userId, DateTimeOffset now, string reason, CancellationToken ct, Guid? keep = null) =>
        db.Sessions.Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != keep)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now)
                .SetProperty(x => x.RevocationReason, reason), ct);

    public async Task<RefreshOwner?> LocateRefreshOwner(byte[] hash, CancellationToken ct)
    {
        var owner = await (from refresh in db.RefreshTokens.AsNoTracking()
                           join session in db.Sessions.AsNoTracking() on refresh.SessionId equals session.Id
                           where refresh.Hash == hash
                           select new { session.UserId, session.Id }).SingleOrDefaultAsync(ct);
        return owner is null ? null : new RefreshOwner(owner.UserId, owner.Id);
    }

    public Task<RefreshToken> LockRefresh(byte[] hash, CancellationToken ct) =>
        db.RefreshTokens.FromSqlInterpolated($"SELECT * FROM iam.refresh_tokens WHERE hash = {hash} FOR UPDATE").SingleAsync(ct);

    public Task<bool> IsCurrentRefresh(Guid? tokenId, Guid sessionId, DateTimeOffset now, CancellationToken ct) =>
        db.RefreshTokens.AnyAsync(t => t.Id == tokenId && t.SessionId == sessionId && t.UsedAt == null && t.ExpiresAt > now, ct);

    public Task<UserSession?> Find(Guid sessionId, Guid userId, CancellationToken ct) =>
        db.Sessions.SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);

    public async Task<PageResult<SessionView>> List(Guid userId, Guid? currentSessionId, SessionFilter filter,
        CancellationToken ct)
    {
        var query = db.Sessions.AsNoTracking().Where(s => s.UserId == userId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = queries.NormalizeName(filter.Search);
            query = query.Where(s => s.Ip!.ToUpper().Contains(search) || s.UserAgent!.ToUpper().Contains(search));
        }

        if (filter.IsActive is { } active)
        {
            var now = clock.GetUtcNow();
            query = query.Where(s => (s.RevokedAt == null && s.ExpiresAt > now && db.RefreshTokens.Any(t =>
                t.SessionId == s.Id && t.UsedAt == null && t.ExpiresAt > now)) == active);
        }

        if (filter.From?.ToUniversalTime() is { } from) query = query.Where(s => s.CreatedAt >= from);
        if (filter.To?.ToUniversalTime() is { } to) query = query.Where(s => s.CreatedAt <= to);
        var items = await query.OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)
            .Select(s => new SessionView(s.Id, s.CreatedAt, s.ExpiresAt,
                db.RefreshTokens.Where(t => t.SessionId == s.Id && t.UsedAt == null)
                    .Select(t => (DateTimeOffset?)t.ExpiresAt).Max(),
                s.RevokedAt, s.Ip, s.UserAgent, s.Id == currentSessionId)).ToArrayAsync(ct);
        return new PageResult<SessionView>(items, await query.CountAsync(ct), filter.Page, filter.PageSize);
    }

    private static DateTimeOffset Earlier(DateTimeOffset left, DateTimeOffset right) => left <= right ? left : right;
}
