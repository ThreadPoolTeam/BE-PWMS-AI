using Authentication.Application;
using Authentication.Application.Features.RefreshSession;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

internal sealed class RefreshSessionHandler(IdentityDbContext db, IdentityQueries queries, IUnitOfWork unit,
    Sessions sessions, IdentityAudit audit, OtpCodes codes, Passwords passwords, TimeProvider clock) : IRefreshSession
{
    public async Task<SessionGrant> Execute(string? secret, OperationContext actor, CancellationToken ct)
    {
        if (!Secrets.IsToken(secret)) throw Errors.InvalidRefresh();
        var hash = Secrets.HashToken(secret!);
        var result = await unit.ExecuteAsync<(SessionGrant? Grant, RefreshDecision Decision)>(async token =>
        {
            var owner = await (
                from refresh in db.RefreshTokens.AsNoTracking()
                join session in db.Sessions.AsNoTracking() on refresh.SessionId equals session.Id
                where refresh.Hash == hash
                select new { session.UserId, session.Id }).SingleOrDefaultAsync(token);
            if (owner is null || (actor.SessionId is { } current && current != owner.Id))
                return (null, RefreshDecision.Invalid);

            // All session and password mutations take the owner lock before touching session or token rows.
            var user = await queries.LockUser(owner.UserId, token);
            var sessionRow = await db.Sessions.SingleAsync(s => s.Id == owner.Id, token);
            var refreshRow = await db.RefreshTokens
                .FromSqlInterpolated($"SELECT * FROM iam.refresh_tokens WHERE hash = {hash} FOR UPDATE")
                .SingleAsync(token);
            var now = clock.GetUtcNow();
            if (user is not { IsActive: true } ||
                sessionRow.RevokedAt is not null || sessionRow.ExpiresAt <= now)
                return (null, RefreshDecision.Invalid);

            var decision = refreshRow.Decide(now);
            if (decision == RefreshDecision.AlreadyRotated && !await db.RefreshTokens.AnyAsync(
                t => t.Id == refreshRow.ReplacedById && t.UsedAt == null && t.ExpiresAt > now, token))
                decision = RefreshDecision.Reused;
            if (decision == RefreshDecision.Reused)
            {
                sessionRow.Revoke(now, "REFRESH_REUSED");
                await codes.Invalidate(user.Id, now, token);
                await passwords.InvalidateResetTokens(user.Id, now, token);
                await db.SaveChangesAsync(token);
                await audit.Write(actor with { UserId = user.Id, Name = user.FullName }, "REFRESH_REUSED", "SESSION",
                    sessionRow.Id, token, after: new { sessionRow.RevokedAt }, reason: "REFRESH_REUSED", succeeded: false);
            }

            if (decision != RefreshDecision.Rotate) return (null, decision);

            var policy = await queries.Policy(token);
            var (replacement, grant) = sessions.Issue(user, sessionRow, policy, now);
            refreshRow.Rotate(now, replacement.Id);
            await db.SaveChangesAsync(token);
            await audit.Write(actor with { UserId = user.Id, Name = user.FullName }, "REFRESH", "SESSION",
                sessionRow.Id, token, after: new { replacement.ExpiresAt });
            return (grant, decision);
        }, ct);

        if (result.Decision == RefreshDecision.AlreadyRotated)
            throw new AppException(409, IdentityCodes.RefreshAlreadyRotated, "Phiên vừa được làm mới");

        return result.Grant ?? throw Errors.InvalidRefresh();
    }
}
