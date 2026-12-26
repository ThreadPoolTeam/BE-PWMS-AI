using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Authentication.Infrastructure;

internal sealed class Passwords(IdentityDbContext db, IPasswordHasher<User> hasher, OtpCodes codes, DummyPassword dummy) : IIdentityPasswords
{
    public PasswordVerificationResult Verify(User user, string hash, string password) =>
        hasher.VerifyHashedPassword(user, hash, password);

    public PasswordVerificationResult VerifyLogin(User? user, string password) =>
        Verify(user ?? dummy.User, string.IsNullOrEmpty(user?.PasswordHash) ? dummy.Hash : user.PasswordHash, password);

    public void UpgradeHash(User user, string password) => user.PasswordHash = hasher.HashPassword(user, password);

    public async Task Change(User user, string? newPassword, string? confirmPassword, SecurityPolicy policy,
        DateTimeOffset now, CancellationToken ct)
    {
        var candidate = newPassword ?? string.Empty;
        CheckPolicy(candidate, confirmPassword, user.UserName!, policy);

        var history = await db.PasswordHistory.AsNoTracking().Where(h => h.UserId == user.Id)
            .OrderByDescending(h => h.CreatedAt).ThenByDescending(h => h.Id)
            .Take(policy.PasswordHistoryCount - 1).Select(h => h.PasswordHash).ToArrayAsync(ct);
        if ((!string.IsNullOrEmpty(user.PasswordHash) && Verify(user, user.PasswordHash, candidate) != PasswordVerificationResult.Failed) ||
            history.Any(hash => Verify(user, hash, candidate) != PasswordVerificationResult.Failed))
            throw new AppException(422, IdentityCodes.PasswordReused, "Mật khẩu đã được sử dụng gần đây",
                new Dictionary<string, string[]> { ["newPassword"] = ["Mật khẩu đã được sử dụng gần đây"] });

        Replace(user, candidate, now, temporary: false);
        await InvalidateResetTokens(user.Id, now, ct);
        await codes.Invalidate(user.Id, now, ct);
    }

    public string IssueTemporary(User user, DateTimeOffset now)
    {
        string password;
        do password = Secrets.TemporaryPassword();
        while (password.Contains(user.UserName!, StringComparison.OrdinalIgnoreCase));

        Replace(user, password, now, temporary: true);
        return password;
    }

    public Task InvalidateResetTokens(Guid userId, DateTimeOffset now, CancellationToken ct) =>
        db.ResetTokens.Where(t => t.UserId == userId && t.InvalidatedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.InvalidatedAt, now), ct);

    private static void CheckPolicy(string candidate, string? confirmation, string userName, SecurityPolicy policy)
    {
        var errors = new Dictionary<string, string[]>();
        if (!policy.AcceptsPassword(candidate, userName))
            errors["newPassword"] = [$"Mật khẩu mới cần từ {policy.PasswordMinLength} đến {SecurityPolicy.PasswordMaxLength} ký tự, có chữ cái và chữ số, và không chứa tên đăng nhập."];
        if (string.IsNullOrEmpty(confirmation) || !string.Equals(candidate, confirmation, StringComparison.Ordinal))
            errors["confirmPassword"] = ["Mật khẩu xác nhận không khớp"];
        if (errors.Count > 0)
            throw new AppException(422, errors.ContainsKey("newPassword") ? IdentityCodes.PasswordPolicy : ApiCodes.ValidationFailed,
                "Dữ liệu mật khẩu chưa hợp lệ", errors);
    }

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
