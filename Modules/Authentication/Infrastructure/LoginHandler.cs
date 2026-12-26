using Authentication.Application;
using Authentication.Application.Features.Login;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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
        var name = request.UserName?.Trim();
        var normalized = name is { Length: > 0 and <= 64 } && !name.Contains(char.MinValue)
            ? queries.NormalizeName(name) : string.Empty;
        var entered = request.Password is { Length: > 0 and <= SecurityPolicy.PasswordMaxLength };
        var password = entered ? request.Password! : " ";
        var snapshot = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.NormalizedUserName == normalized, ct);
        var initialVerification = Verify(snapshot, password);

        var grant = await unit.ExecuteAsync(async token =>
        {
            var user = await queries.LockUserByName(normalized, token);
            var hasPassword = !string.IsNullOrEmpty(user?.PasswordHash);
            // A reset or account change may have committed after reading the credential snapshot.
            var verification = user?.Id == snapshot?.Id && user?.PasswordHash == snapshot?.PasswordHash
                ? initialVerification : Verify(user, password);
            var now = clock.GetUtcNow();
            var policy = await queries.Policy(token);
            var subject = actor with { UserId = user?.Id, Name = user?.FullName };
            if (user is null || !user.IsActive || user.IsLocked(now) || !entered || !hasPassword ||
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

                else
                {
                    await db.Database.ExecuteSqlRawAsync("SELECT 1", token);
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

    private PasswordVerificationResult Verify(User? user, string password) =>
        passwords.Verify(user ?? dummy.User, string.IsNullOrEmpty(user?.PasswordHash) ? dummy.Hash : user.PasswordHash,
            password);
}
