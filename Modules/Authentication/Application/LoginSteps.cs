using Authentication.Domain;
using BuildingBlocks.Exceptions;
using Pwms.Persistence;

namespace Authentication.Application;

/// <summary>The second step of a login: which one an account needs, and the checks every answer goes through.</summary>
internal sealed class LoginSteps(IIdentityAccounts accounts, ITwoStepStore store, LoginAttempts attempts,
    IIdentitySessions sessions, IIdentityOtp codes, IIdentityAudit audit, IUnitOfWork unit, SignInProtection protection,
    TimeProvider clock)
{
    /// <summary>Starts the second step after a correct password. Null when the login needs none.</summary>
    public async Task<PendingLogin?> Require(User user, BrowserTokens browser, OperationContext actor, DateTimeOffset now, CancellationToken ct)
    {
        if (await MethodFor(user.Id, user.EmailConfirmed, ct) is not { } method) return null;
        if (method == LoginChallenge.Email && await store.IsTrusted(user.Id, browser.Devices, now, ct)) return null;

        // Signing in again in the same browser continues with the code already sent.
        if (await store.Find(browser.Challenge, user.Id, now, ct) is { } open && open.Method == method)
            return new PendingLogin(browser.Challenge!, method, open.ExpiresAt);

        var (token, challenge) = store.Open(user.Id, method, now);
        if (method != LoginChallenge.App && await store.SendCode(challenge, actor, now, ct) is { } seconds)
            throw Errors.CodeCooldown(seconds);
        await accounts.Save(ct);
        return new PendingLogin(token, method, challenge.ExpiresAt);
    }

    /// <summary>Runs one answer to the second step. A null result means the code was wrong, which counts as a failed login.</summary>
    public async Task<T> Answer<T>(string? token, string[] methods, OperationContext actor,
        Func<StepContext, CancellationToken, Task<T?>> attempt, CancellationToken ct) where T : class
    {
        if (!Secrets.IsToken(token)) throw Errors.InvalidLoginStep();
        await attempts.RequireOpenAddress(actor.Ip, ct);
        var (result, error) = await unit.ExecuteAsync<(T?, AppException?)>(async transaction =>
        {
            var owner = await store.FindOwner(token!, transaction);
            var user = await accounts.LockUser(owner ?? Guid.Empty, transaction);
            var now = clock.GetUtcNow();
            if (user is not { IsActive: true } || await store.Find(token, user.Id, now, transaction) is not { } challenge ||
                !methods.Contains(challenge.Method) || await MethodFor(user.Id, user.EmailConfirmed, transaction) != challenge.Method)
                return (null, Errors.InvalidLoginStep());

            if (user.IsLocked(now)) return (null, Errors.AccountLocked(user.LockoutEnd!.Value - now));

            var policy = await accounts.Policy(transaction);
            var subject = actor with { UserId = user.Id, Name = user.FullName };
            if (await attempt(new StepContext(user, challenge, policy, subject, now), transaction) is { } answered)
                return (answered, null);

            challenge.Fail(now);
            var lockedUntil = await attempts.Fail(user, user.NormalizedEmail!, policy, subject, now, transaction);
            await audit.Write(subject, "LOGIN", "USER", user.Id, transaction, succeeded: false, reason: IdentityCodes.OtpInvalid);
            return (null, lockedUntil is { } until ? Errors.AccountLocked(until - now) : Errors.InvalidOtp());
        }, ct);
        return result ?? throw error!;
    }

    /// <summary>Creates the session. Only here are earlier failures forgotten, so a correct password alone does not reset them.</summary>
    public async Task<SessionGrant> SignIn(User user, SecurityPolicy policy, OperationContext subject, DateTimeOffset now, CancellationToken ct)
    {
        user.ClearLockout();
        var session = sessions.Create(user, subject, policy, now);
        if (!user.EmailConfirmed) await codes.QueueVerification(user.Id, subject, ct);
        var (_, issued) = sessions.Issue(user, session, policy, now);
        await accounts.Save(ct);
        await audit.Write(subject, "LOGIN", "SESSION", session.Id, ct, after: new { session.ExpiresAt });
        return issued;
    }

    /// <summary>The second step this account needs, or null for none.</summary>
    public async Task<string?> MethodFor(Guid userId, bool emailConfirmed, CancellationToken ct)
    {
        if (!protection.TwoStep) return null;
        if ((await accounts.UserPermissions(userId, ct)).Intersect(Access.AdministrativePermissions).Any())
            return await store.HasApp(userId, ct) ? LoginChallenge.App : LoginChallenge.AppSetup;

        // An unverified address already has to be confirmed with an emailed code before the session can be used.
        return emailConfirmed ? LoginChallenge.Email : null;
    }
}

internal sealed record StepContext(User User, LoginChallenge Challenge, SecurityPolicy Policy, OperationContext Subject, DateTimeOffset Now);
