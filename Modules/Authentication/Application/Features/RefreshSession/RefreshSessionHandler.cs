using Authentication.Domain;
using BuildingBlocks.Exceptions;
using Pwms.Persistence;

namespace Authentication.Application.Features.RefreshSession;

internal sealed class RefreshSessionHandler(IIdentityAccounts accounts, IUnitOfWork unit,
    IIdentitySessions sessions, IIdentityAudit audit, IIdentityOtp codes, IIdentityPasswords passwords, TimeProvider clock)
    : IRefreshSession
{
    public async Task<SessionGrant> Execute(string? secret, OperationContext actor, CancellationToken ct)
    {
        if (!Secrets.IsToken(secret)) throw Errors.InvalidRefresh();
        var hash = Secrets.HashToken(secret!);
        var result = await unit.ExecuteAsync<(SessionGrant? Grant, RefreshDecision Decision)>(async token =>
        {
            var owner = await sessions.LocateRefreshOwner(hash, token);
            if (owner is null || (actor.SessionId is { } current && current != owner.SessionId))
                return (null, RefreshDecision.Invalid);

            // Session and password mutations take the owner lock before changing a session or token.
            var user = await accounts.LockUser(owner.UserId, token);
            var session = await sessions.Find(owner.SessionId, owner.UserId, token);
            var refresh = await sessions.LockRefresh(hash, token);
            var now = clock.GetUtcNow();
            // Whoever holds the current token of a session that deactivation ended was signed in, so they may know why.
            if (user is { IsActive: false } && session is { RevocationReason: null or "USER_DEACTIVATED" } && session.ExpiresAt > now &&
                refresh is { UsedAt: null } && refresh.ExpiresAt > now)
                throw Errors.AccountDeactivated();
            if (user is not { IsActive: true } || session is null || session.RevokedAt is not null || session.ExpiresAt <= now)
                return (null, RefreshDecision.Invalid);

            var decision = refresh.Decide(now);
            if (decision == RefreshDecision.AlreadyRotated &&
                !await sessions.IsCurrentRefresh(refresh.ReplacedById, session.Id, now, token))
                decision = RefreshDecision.Reused;

            var subject = actor with { UserId = user.Id, Name = user.FullName };
            if (decision == RefreshDecision.Reused)
            {
                session.Revoke(now, "REFRESH_REUSED");
                await codes.Invalidate(user.Id, now, token);
                await passwords.InvalidateResetTokens(user.Id, now, token);
                await accounts.Save(token);
                await audit.Write(subject, "REFRESH_REUSED", "SESSION", session.Id, token,
                    after: new { session.RevokedAt }, reason: "REFRESH_REUSED", succeeded: false);
            }
            if (decision != RefreshDecision.Rotate) return (null, decision);

            var policy = await accounts.Policy(token);
            var (replacement, grant) = sessions.Issue(user, session, policy, now);
            refresh.Rotate(now, replacement.Id);
            await accounts.Save(token);
            await audit.Write(subject, "REFRESH", "SESSION", session.Id, token, after: new { replacement.ExpiresAt });
            return (grant, decision);
        }, ct);

        if (result.Decision == RefreshDecision.AlreadyRotated)
            throw new AppException(409, IdentityCodes.RefreshAlreadyRotated, "Phiên vừa được làm mới");

        return result.Grant ?? throw Errors.InvalidRefresh();
    }
}
