using Authentication.Application;
using Authentication.Application.Features.Logout;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

internal sealed class LogoutHandler(IdentityDbContext db, IdentityQueries queries, IUnitOfWork unit,
    IdentityAudit audit, OtpCodes codes, Passwords passwords, TimeProvider clock) : ILogout
{
    public Task Execute(string? refreshToken, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var requestedAt = clock.GetUtcNow();
            var sessionId = actor.SessionId;
            var userId = actor.UserId;
            byte[]? hash = null;
            if (sessionId is null && Secrets.IsToken(refreshToken))
            {
                hash = Secrets.HashToken(refreshToken!);
                var owner = await (from refresh in db.RefreshTokens.AsNoTracking()
                                   join session in db.Sessions.AsNoTracking() on refresh.SessionId equals session.Id
                                   where refresh.Hash == hash
                                   select new { session.Id, session.UserId }).SingleOrDefaultAsync(token);
                sessionId = owner?.Id;
                userId = owner?.UserId;
            }

            if (sessionId is not { } id || userId is not { } ownerId) return false;
            var user = await queries.LockUser(ownerId, token);
            if (user is null) return false;
            var sessionRow = await db.Sessions.SingleOrDefaultAsync(s =>
                s.Id == id && s.UserId == ownerId && s.RevokedAt == null, token);
            if (sessionRow is null) return false;

            var now = clock.GetUtcNow();
            if (hash is not null && !await CanLogOutWithRefresh(id, hash, requestedAt, now, token)) return false;
            sessionRow.Revoke(now, "LOGOUT");
            await codes.Invalidate(user.Id, now, token);
            await passwords.InvalidateResetTokens(user.Id, now, token);
            await db.SaveChangesAsync(token);
            await audit.Write(actor with { UserId = user.Id, Name = user.FullName }, "LOGOUT", "SESSION", id, token,
                after: new { sessionRow.RevokedAt });
            return true;
        }, ct);

    private async Task<bool> CanLogOutWithRefresh(Guid sessionId, byte[] hash, DateTimeOffset requestedAt,
        DateTimeOffset now, CancellationToken ct)
    {
        var refresh = await db.RefreshTokens.AsNoTracking()
            .SingleAsync(t => t.SessionId == sessionId && t.Hash == hash, ct);
        return refresh.Decide(requestedAt) switch
        {
            RefreshDecision.Rotate => true,
            RefreshDecision.AlreadyRotated => await db.RefreshTokens.AnyAsync(t =>
                t.Id == refresh.ReplacedById && t.SessionId == sessionId && t.UsedAt == null && t.ExpiresAt > now, ct),
            _ => false,
        };
    }
}
