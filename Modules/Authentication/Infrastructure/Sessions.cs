using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure;

internal sealed class Sessions(IdentityDbContext db, IdentityQueries queries, TimeProvider clock)
{
    public async Task<SessionIdentity?> Read(Guid userId, Guid sessionId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var identity = await (
            from session in db.Sessions.AsNoTracking()
            join user in db.Users.AsNoTracking() on session.UserId equals user.Id
            where session.Id == sessionId && user.Id == userId && user.IsActive &&

                  session.RevokedAt == null && session.ExpiresAt > now &&
                  db.RefreshTokens.Any(t => t.SessionId == session.Id && t.UsedAt == null && t.ExpiresAt > now)
            select new { user.FullName, user.MustChangePassword, user.EmailConfirmed,
                user.TemporaryPasswordExpiresAt, session.EmailVerifiedAt }).SingleOrDefaultAsync(ct);
        return identity is null ? null : new SessionIdentity(userId, sessionId, identity.FullName,
            identity.MustChangePassword, await queries.UserPermissions(userId, ct), UserSession.IsEmailVerified(identity.EmailConfirmed,
                identity.MustChangePassword, identity.TemporaryPasswordExpiresAt, identity.EmailVerifiedAt));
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
        var refreshExpiry = Earlier(now.AddMinutes(policy.SessionIdleMinutes), session.ExpiresAt);
        var token = new RefreshToken { SessionId = session.Id, Hash = Secrets.HashToken(secret), ExpiresAt = refreshExpiry };
        db.RefreshTokens.Add(token);
        var grant = new SessionGrant(user.Id, session.Id, secret,
            Earlier(now.AddMinutes(15), refreshExpiry), refreshExpiry, user.MustChangePassword, session.IsEmailVerified(user));
        return (token, grant);
    }

    public Task<int> Revoke(Guid userId, DateTimeOffset now, string reason, CancellationToken ct, Guid? keep = null) =>
        db.Sessions.Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != keep)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now)
                .SetProperty(x => x.RevocationReason, reason), ct);

    private static DateTimeOffset Earlier(DateTimeOffset left, DateTimeOffset right) => left <= right ? left : right;
}
