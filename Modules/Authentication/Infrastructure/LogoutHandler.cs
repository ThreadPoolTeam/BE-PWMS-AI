using Authentication.Application;
using Authentication.Application.Features.Logout;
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
            var sessionId = actor.SessionId;
            var userId = actor.UserId;
            var now = clock.GetUtcNow();
            if (sessionId is null && Secrets.IsToken(refreshToken))
            {
                var hash = Secrets.HashToken(refreshToken!);
                var owner = await (from refresh in db.RefreshTokens.AsNoTracking()
                                   join session in db.Sessions.AsNoTracking() on refresh.SessionId equals session.Id
                                   where refresh.Hash == hash && refresh.ExpiresAt > now && refresh.UsedAt == null
                                   select new { session.Id, session.UserId }).SingleOrDefaultAsync(token);
                sessionId = owner?.Id;
                userId = owner?.UserId;
            }

            if (sessionId is not { } id || userId is not { } ownerId) return false;
            var user = await queries.LockUser(ownerId, token);
            var sessionRow = await db.Sessions.SingleOrDefaultAsync(s =>
                s.Id == id && s.UserId == ownerId && s.RevokedAt == null, token);
            if (user is null || sessionRow is null) return false;

            sessionRow.Revoke(now, "LOGOUT");
            await codes.Invalidate(user.Id, now, token);
            await passwords.InvalidateResetTokens(user.Id, now, token);
            await db.SaveChangesAsync(token);
            await audit.Write(actor with { UserId = user.Id, Name = user.FullName }, "LOGOUT", "SESSION", id, token,
                after: new { sessionRow.RevokedAt });
            return true;
        }, ct);
}
