using Pwms.Persistence;

namespace Authentication.Application.Features.Logout;

internal sealed class LogoutHandler(IIdentityAccounts accounts, IIdentitySessions sessions, IUnitOfWork unit,
    IIdentityAudit audit, IIdentityOtp codes, IIdentityPasswords passwords, TimeProvider clock) : ILogout
{
    public Task Execute(string? refreshToken, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var sessionId = actor.SessionId;
            var userId = actor.UserId;
            if (sessionId is null && Secrets.IsToken(refreshToken))
            {
                // A concurrent refresh may already have rotated this token, so any token of the session can end it.
                var owner = await sessions.LocateRefreshOwner(Secrets.HashToken(refreshToken!), token);
                sessionId = owner?.SessionId;
                userId = owner?.UserId;
            }

            if (sessionId is not { } id || userId is not { } ownerId) return false;
            var user = await accounts.LockUser(ownerId, token);
            if (user is null) return false;
            var session = await sessions.Find(id, ownerId, token);
            if (session is null || session.RevokedAt is not null) return false;

            var now = clock.GetUtcNow();
            session.Revoke(now, "LOGOUT");
            await codes.Invalidate(user.Id, now, token);
            await passwords.InvalidateResetTokens(user.Id, now, token);
            await accounts.Save(token);
            await audit.Write(actor with { UserId = user.Id, Name = user.FullName }, "LOGOUT", "SESSION", id, token,
                after: new { session.RevokedAt });
            return true;
        }, ct);
}
