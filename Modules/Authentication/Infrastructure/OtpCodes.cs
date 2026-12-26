using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

internal sealed class OtpCodes(IdentityDbContext db, IDataProtectionProvider protection, IOutbox outbox, TimeProvider clock)
{
    public const string VerifyEmail = "VERIFY_EMAIL";
    public const string ResetPassword = "RESET_PASSWORD";
    public const string VerificationRequested = "EMAIL_VERIFICATION_REQUESTED";
    private readonly IDataProtector _protector = protection.CreateProtector("PWMS.EmailOtp.v1");

    public async Task QueueVerification(Guid userId, OperationContext actor, CancellationToken ct)
    {
        var since = clock.GetUtcNow().AddSeconds(-60);
        if (await db.Otps.AnyAsync(x => x.UserId == userId && x.Purpose == VerifyEmail && x.CreatedAt > since, ct))
            return;

        var id = userId.ToString();
        var alreadyQueued = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM infra.outbox
            WHERE destination = 'MAIL' AND event_type = {VerificationRequested}
                AND created_at > {since} AND payload->>'userId' = {id}
            """).AnyAsync(ct);
        if (alreadyQueued) return;

        await outbox.AddAsync(Guid.CreateVersion7(), OutboxDestination.Mail, VerificationRequested,
            new UserMailRequest(userId, actor.TraceId), ct);
    }
    public async Task<string?> Issue(User user, string purpose, DateTimeOffset now, CancellationToken ct)
    {
        var recent = await db.Otps.AsNoTracking().Where(x =>
                x.UserId == user.Id && x.Purpose == purpose && x.CreatedAt > now.AddHours(-1))
            .OrderByDescending(x => x.CreatedAt).Select(x => x.CreatedAt).Take(5).ToArrayAsync(ct);
        if (recent.Length >= 5 || (recent.Length > 0 && recent[0] > now.AddSeconds(-60))) return null;

        await Invalidate(user.Id, now, ct, purpose);
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        db.Otps.Add(new EmailOtp { UserId = user.Id, Purpose = purpose, CreatedAt = now,
            ExpiresAt = now.AddMinutes(10), ProtectedCode = _protector.Protect(code) });
        await db.SaveChangesAsync(ct);
        return code;
    }

    public async Task<bool> Consume(Guid? userId, string purpose, string? input, CancellationToken ct)
    {
        var code = await db.Otps.Where(x => x.UserId == userId && x.Purpose == purpose && x.InvalidatedAt == null)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var validInput = RequestRules.IsOtp(input?.Trim());
        var dummy = _protector.Protect("000000");
        var expected = code?.ProtectedCode ?? dummy;
        var matches = CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(_protector.Unprotect(expected)), Encoding.ASCII.GetBytes(validInput ? input!.Trim() : "000000"));
        var now = clock.GetUtcNow();
        if (code is null || !code.IsUsable(now)) return false;
        if (validInput && matches) code.InvalidatedAt = now;
        else code.Fail(now);
        await db.SaveChangesAsync(ct);
        return validInput && matches;
    }

    public Task Invalidate(Guid userId, DateTimeOffset now, CancellationToken ct, string? purpose = null) =>
        db.Otps.Where(x => x.UserId == userId && x.InvalidatedAt == null && (purpose == null || x.Purpose == purpose))
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.InvalidatedAt, now), ct);

    public static bool InvitationExpired(User user, DateTimeOffset now) =>
        user.ActivatedAt is null && user.MustChangePassword &&
        (string.IsNullOrEmpty(user.PasswordHash) || user.TemporaryPasswordExpiresAt <= now);

    public static AppException Invalid() => new(422, IdentityCodes.OtpInvalid, "Mã xác thực không đúng hoặc đã hết hạn");
}

internal sealed record UserMailRequest(Guid UserId, string TraceId);
