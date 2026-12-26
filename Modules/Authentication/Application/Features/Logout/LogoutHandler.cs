using Authentication.Domain;
using Pwms.Persistence;

namespace Authentication.Application.Features.Logout;

internal sealed class LogoutHandler(IIdentityAccounts accounts, IIdentitySessions sessions, IUnitOfWork unit,
    IIdentityAudit audit, IIdentityOtp codes, IIdentityPasswords passwords, TimeProvider clock) : ILogout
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
                var owner = await sessions.LocateRefreshOwner(hash, token);
                sessionId = owner?.SessionId;
                userId = owner?.UserId;
            }

            if (sessionId is not { } id || userId is not { } ownerId) return false;
            var user = await accounts.LockUser(ownerId, token);
            if (user is null) return false;
            var session = await sessions.Find(id, ownerId, token);
            if (session is null || session.RevokedAt is not null) return false;

            var now = clock.GetUtcNow();
            if (hash is not null && !await CanLogOutWithRefresh(id, hash, requestedAt, now, token)) return false;
            session.Revoke(now, "LOGOUT");
            await codes.Invalidate(user.Id, now, token);
            await passwords.InvalidateResetTokens(user.Id, now, token);
            await accounts.Save(token);
            await audit.Write(actor with { UserId = user.Id, Name = user.FullName }, "LOGOUT", "SESSION", id, token,
                after: new { session.RevokedAt });
            return true;
        }, ct);

    private async Task<bool> CanLogOutWithRefresh(Guid sessionId, byte[] hash, DateTimeOffset requestedAt,
        DateTimeOffset now, CancellationToken ct)
    {
        var refresh = await sessions.ReadRefresh(sessionId, hash, ct);
        return refresh.Decide(requestedAt) switch
        {
            RefreshDecision.Rotate => true,
            RefreshDecision.AlreadyRotated => await sessions.IsCurrentRefresh(refresh.ReplacedById, sessionId, now, ct),
            _ => false,
        };
    }
}
