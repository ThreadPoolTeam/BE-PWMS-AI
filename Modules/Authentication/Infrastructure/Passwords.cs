using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure;

internal sealed class Passwords(IdentityDbContext db, IPasswordHasher<User> hasher)
{
    public PasswordVerificationResult Verify(User user, string hash, string password) =>
        hasher.VerifyHashedPassword(user, hash, password);

    public void UpgradeHash(User user, string password) => user.PasswordHash = hasher.HashPassword(user, password);

    public async Task Change(User user, string password, SecurityPolicy policy, DateTimeOffset now, CancellationToken ct)
    {
        if (!policy.AcceptsPassword(password, user.UserName!))
            throw InvalidPassword(IdentityCodes.PasswordPolicy, "Mật khẩu không đáp ứng chính sách bảo mật");

        var history = await db.PasswordHistory.AsNoTracking().Where(h => h.UserId == user.Id)
            .OrderByDescending(h => h.CreatedAt).ThenByDescending(h => h.Id)
            .Take(policy.PasswordHistoryCount - 1).Select(h => h.PasswordHash).ToArrayAsync(ct);
        if ((!string.IsNullOrEmpty(user.PasswordHash) && Verify(user, user.PasswordHash, password) != PasswordVerificationResult.Failed) ||
            history.Any(hash => Verify(user, hash, password) != PasswordVerificationResult.Failed))
            throw InvalidPassword(IdentityCodes.PasswordReused, "Mật khẩu đã được sử dụng gần đây");

        Replace(user, password, now, temporary: false);
        await InvalidateResetTokens(user.Id, now, ct);
    }

    public string IssueTemporary(User user, SecurityPolicy policy, DateTimeOffset now)
    {
        string password;
        do password = Secrets.TemporaryPassword();
        while (!policy.AcceptsPassword(password, user.UserName!));

        Replace(user, password, now, temporary: true);
        return password;
    }

    public Task InvalidateResetTokens(Guid userId, DateTimeOffset now, CancellationToken ct) =>
        db.ResetTokens.Where(t => t.UserId == userId && t.InvalidatedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.InvalidatedAt, now), ct);

    private static AppException InvalidPassword(string code, string message) =>
        new(422, code, message, new Dictionary<string, string[]> { ["newPassword"] = [message] });

    private void Replace(User user, string password, DateTimeOffset now, bool temporary)
    {
        if (user.PasswordHash is { Length: > 0 } previous)
            db.PasswordHistory.Add(new PasswordHistory(Guid.CreateVersion7(), user.Id, previous, now));

        user.PasswordHash = hasher.HashPassword(user, password);
        user.MustChangePassword = temporary;
        user.TemporaryPasswordExpiresAt = temporary ? now.AddHours(72) : null;
        user.ClearLockout();
    }
}
