namespace Authentication.Application.Features.RevokeUserSessions;

internal sealed class RevokeUserSessionsHandler(UserAccountChanges changes, IIdentityOtp codes,
    IIdentityPasswords passwords, IIdentitySessions sessions) : IRevokeUserSessions
{
    public async Task Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        await changes.Execute(id, request.Version, actor, "USER_SESSIONS_REVOKED", request.Reason, async (user, _, now, token) =>
        {
            await codes.Invalidate(user.Id, now, token);
            await passwords.InvalidateResetTokens(user.Id, now, token);
            return new { sessions = await sessions.Revoke(user.Id, now, "ADMIN_SESSION_REVOCATION", token) };
        }, ct);
}
