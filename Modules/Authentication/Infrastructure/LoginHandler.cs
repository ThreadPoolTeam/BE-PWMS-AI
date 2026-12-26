using Authentication.Application;
using Authentication.Application.Features.Login;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.AspNetCore.Identity;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

internal sealed class DummyPassword(IPasswordHasher<User> hasher)
{
    public User User { get; } = new()
    {
        EmployeeCode = string.Empty, NormalizedEmployeeCode = string.Empty, FullName = string.Empty, Department = string.Empty
    };

    private string? _hash;
    public string Hash => LazyInitializer.EnsureInitialized(ref _hash, () => hasher.HashPassword(User, Secrets.Token()));
}

internal sealed class LoginHandler(IdentityDbContext db, IdentityQueries queries, IUnitOfWork unit,
    Sessions sessions, Passwords passwords, DummyPassword dummy, IdentityAudit audit, OtpCodes codes, TimeProvider clock) : ILogin
{
    public async Task<SessionGrant> Execute(LoginRequest request, OperationContext actor, CancellationToken ct)
    {
        var grant = await unit.ExecuteAsync(async token =>
        {
            var name = request.UserName?.Trim();
            var user = name is { Length: > 0 and <= 64 } && !name.Contains(char.MinValue)
                ? await queries.LockUserByName(queries.NormalizeName(name), token)
                : null;
            var hasValidInput = request.Password is { Length: > 0 and <= SecurityPolicy.PasswordMaxLength };
            var hasPassword = !string.IsNullOrEmpty(user?.PasswordHash);
            var verification = passwords.Verify(user ?? dummy.User, hasPassword ? user!.PasswordHash! : dummy.Hash,
                hasValidInput ? request.Password! : " ");
            var now = clock.GetUtcNow();
            var policy = await queries.Policy(token);
            var subject = actor with { UserId = user?.Id, Name = user?.FullName };
            if (user is null || !user.IsActive || user.IsLocked(now) || !hasValidInput || !hasPassword ||
                (user.MustChangePassword && user.TemporaryPasswordExpiresAt <= now) ||
                verification == PasswordVerificationResult.Failed)
            {
                if (user is { IsActive: true } && !user.IsLocked(now))
                {
                    var before = new { user.AccessFailedCount, user.LockoutEnd };
                    if (user.RecordFailedLogin(now, policy))
                    {
                        await audit.Write(subject, "ACCOUNT_LOCKED", "USER", user.Id, token, before,
                            new { user.AccessFailedCount, user.LockoutEnd });
                    }
                    await db.SaveChangesAsync(token);
                }

                await audit.Write(subject, "LOGIN", "USER", user?.Id, token, succeeded: false,
                    reason: "INVALID_CREDENTIALS");
                return null;
            }

            user.ClearLockout();
            user.ActivatedAt ??= now;

            if (verification == PasswordVerificationResult.SuccessRehashNeeded)
                passwords.UpgradeHash(user, request.Password!);

            var session = sessions.Create(user, actor, policy, now);
            if (!session.IsEmailVerified(user)) await codes.QueueVerification(user.Id, subject, token);
            var (_, issued) = sessions.Issue(user, session, policy, now);
            await db.SaveChangesAsync(token);
            await audit.Write(subject, "LOGIN", "SESSION", session.Id, token, after: new { session.ExpiresAt });
            return issued;
        }, ct);

        return grant ?? throw Errors.InvalidCredentials();
    }
}
