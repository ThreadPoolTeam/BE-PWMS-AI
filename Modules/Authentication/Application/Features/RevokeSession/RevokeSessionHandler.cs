using Pwms.Persistence;

namespace Authentication.Application.Features.RevokeSession;

internal sealed class RevokeSessionHandler(IIdentityAccounts accounts, IIdentitySessions sessions, IIdentityOtp codes,
    IIdentityPasswords passwords, IIdentityAudit audit, IUnitOfWork unit, TimeProvider clock) : IRevokeSession
{
    public Task Execute(Guid id, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var owner = await accounts.RequireActor(actor, now, token);
            var session = await sessions.Find(id, owner.Id, token) ?? throw Errors.NotFound();
            if (session.RevokedAt is not null) return false;
            session.Revoke(now, "PROFILE_SESSION_REVOCATION");
            await codes.Invalidate(session.UserId, now, token);
            await passwords.InvalidateResetTokens(session.UserId, now, token);
            await accounts.Save(token);
            await audit.Write(actor, "SESSION_REVOKED", "SESSION", id, token, after: new { session.RevokedAt });
            return true;
        }, ct);
}
