using Authentication.Domain;
using BuildingBlocks.Exceptions;
using Microsoft.AspNetCore.Identity;
using Pwms.Persistence;

namespace Authentication.Application.Features.Login;

internal sealed class LoginHandler(IIdentityAccounts accounts, IUnitOfWork unit, IIdentityPasswords passwords,
    IIdentityAudit audit, LoginAttempts attempts, LoginSteps steps, IHumanCheck human, TimeProvider clock) : ILogin
{
    public async Task<LoginResult> Execute(LoginRequest request, BrowserTokens browser, OperationContext actor, CancellationToken ct)
    {
        await attempts.RequireOpenAddress(actor.Ip, ct);
        await human.Verify(request.TurnstileToken, actor.Ip, await accounts.Policy(ct), ct);

        var normalized = RequestRules.IsEmail(request.Email) ? accounts.NormalizeEmail(request.Email!) : string.Empty;
        var entered = request.Password is { Length: > 0 and <= SecurityPolicy.PasswordMaxLength };
        var password = entered ? request.Password! : " ";
        var snapshot = await accounts.LookupLogin(normalized, ct);
        var initialVerification = passwords.VerifyLogin(snapshot, password);

        var (result, error) = await unit.ExecuteAsync<(LoginResult?, AppException?)>(async token =>
        {
            var user = await accounts.LockUserByEmail(normalized, token);
            // A reset or account change may have committed after reading the credential snapshot.
            var verification = user?.Id == snapshot?.Id && user?.PasswordHash == snapshot?.PasswordHash
                ? initialVerification : passwords.VerifyLogin(user, password);
            var correct = entered && !string.IsNullOrEmpty(user?.PasswordHash) && verification != PasswordVerificationResult.Failed;
            var now = clock.GetUtcNow();
            var policy = await accounts.Policy(token);
            var subject = actor with { UserId = user?.Id, Name = user?.FullName };

            // Checked before the password result, so a locked account answers the same to a right and a wrong password.
            if (await attempts.LockedUntil(user, normalized, now, token) is { } lockedUntil)
            {
                await attempts.CountAddress(policy, actor.Ip, now, token);
                return (null, await Refuse(Errors.AccountLocked(lockedUntil - now)));
            }

            if (!correct)
                return (null, await Refuse(await attempts.Fail(user, normalized, policy, subject, now, token) is { } until
                    ? Errors.AccountLocked(until - now) : Errors.InvalidCredentials()));

            if (!user!.IsActive) return (null, await Refuse(Errors.AccountDeactivated()));

            if (verification == PasswordVerificationResult.SuccessRehashNeeded)
                passwords.UpgradeHash(user, request.Password!);
            if (await steps.Require(user, browser, subject, now, token) is { } pending) return (new LoginResult(null, pending), null);
            return (new LoginResult(await steps.SignIn(user, policy, subject, now, token), null), null);

            async Task<AppException> Refuse(AppException refusal)
            {
                await audit.Write(subject, "LOGIN", "USER", user?.Id, token, succeeded: false, reason: refusal.Code);
                return refusal;
            }
        }, ct);

        return result ?? throw error!;
    }
}
