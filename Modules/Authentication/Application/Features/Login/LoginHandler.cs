using Authentication.Domain;
using Microsoft.AspNetCore.Identity;
using Pwms.Persistence;

namespace Authentication.Application.Features.Login;

internal sealed class LoginHandler(IIdentityAccounts accounts, IUnitOfWork unit, IIdentitySessions sessions,
    IIdentityPasswords passwords, IIdentityAudit audit, IIdentityOtp codes, TimeProvider clock) : ILogin
{
    public async Task<SessionGrant> Execute(LoginRequest request, OperationContext actor, CancellationToken ct)
    {
        var name = request.UserName?.Trim();
        var normalized = name is { Length: > 0 and <= 64 } && !name.Contains(char.MinValue)
            ? accounts.NormalizeName(name) : string.Empty;
        var entered = request.Password is { Length: > 0 and <= SecurityPolicy.PasswordMaxLength };
        var password = entered ? request.Password! : " ";
        var snapshot = await accounts.LookupLogin(normalized, ct);
        var initialVerification = passwords.VerifyLogin(snapshot, password);

        var grant = await unit.ExecuteAsync(async token =>
        {
            var user = await accounts.LockUserByName(normalized, token);
            var hasPassword = !string.IsNullOrEmpty(user?.PasswordHash);
            // A reset or account change may have committed after reading the credential snapshot.
            var verification = user?.Id == snapshot?.Id && user?.PasswordHash == snapshot?.PasswordHash
                ? initialVerification : passwords.VerifyLogin(user, password);
            var now = clock.GetUtcNow();
            var policy = await accounts.Policy(token);
            var subject = actor with { UserId = user?.Id, Name = user?.FullName };
            if (user is null || !user.IsActive || user.IsLocked(now) || !entered || !hasPassword ||
                (user.MustChangePassword && user.TemporaryPasswordExpiresAt <= now) ||
                verification == PasswordVerificationResult.Failed)
            {
                if (user is { IsActive: true } && !user.IsLocked(now))
                {
                    var before = new { user.AccessFailedCount, user.LockoutEnd };
                    if (user.RecordFailedLogin(now, policy))
                        await audit.Write(subject, "ACCOUNT_LOCKED", "USER", user.Id, token,
                            before, new { user.AccessFailedCount, user.LockoutEnd });
                    await accounts.Save(token);
                }
                else await accounts.CheckConnection(token);

                await audit.Write(subject, "LOGIN", "USER", user?.Id, token, succeeded: false,
                    reason: IdentityCodes.InvalidCredentials);
                return null;
            }

            user.ClearLockout();
            user.ActivatedAt ??= now;
            if (verification == PasswordVerificationResult.SuccessRehashNeeded)
                passwords.UpgradeHash(user, request.Password!);

            var session = sessions.Create(user, actor, policy, now);
            if (!session.IsEmailVerified(user)) await codes.QueueVerification(user.Id, subject, token);
            var (_, issued) = sessions.Issue(user, session, policy, now);
            await accounts.Save(token);
            await audit.Write(subject, "LOGIN", "SESSION", session.Id, token, after: new { session.ExpiresAt });
            return issued;
        }, ct);

        return grant ?? throw Errors.InvalidCredentials();
    }
}
