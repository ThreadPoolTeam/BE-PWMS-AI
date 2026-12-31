using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Authentication.Application;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

internal sealed class OtpCodes(IdentityDbContext db, IDataProtectionProvider protection, IOutbox outbox, ISecurityAlerts alerts, IdentityQueries queries,
    TimeProvider clock, ILogger<OtpCodes> logger) : IIdentityOtp
{
    public const string VerificationRequested = "EMAIL_VERIFICATION_REQUESTED";
    private readonly IDataProtector _protector = protection.CreateProtector("PWMS.EmailOtp.v1");

    public async Task<int?> QueueVerification(Guid userId, OperationContext actor, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var nextIssue = await NextIssue(userId, EmailOtp.VerifyEmail, now, ct);
        var since = now.AddSeconds(-60);
        var id = userId.ToString();
        var queuedAt = await db.Database.SqlQuery<DateTimeOffset?>($"""
            SELECT created_at AS "Value" FROM infra.outbox
            WHERE destination = 'MAIL' AND event_type = 'EMAIL_VERIFICATION_REQUESTED'
                AND created_at > {since} AND payload->>'userId' = {id}
            ORDER BY created_at DESC LIMIT 1
            """).FirstOrDefaultAsync(ct);

        if (queuedAt?.AddSeconds(60) is { } nextQueue && nextQueue > nextIssue) nextIssue = nextQueue;
        if (nextIssue > now) return (int)Math.Ceiling((nextIssue - now).TotalSeconds);

        await outbox.AddAsync(Guid.CreateVersion7(), OutboxDestination.Mail, VerificationRequested,
            new UserMailRequest(userId, actor.TraceId), ct);
        return null;
    }

    public async Task<(string Code, DateTimeOffset ExpiresAt)?> Issue(User user, string purpose, Guid deliveryId, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Otps.SingleOrDefaultAsync(x => x.DeliveryId == deliveryId, ct);
        if (existing is not null)
        {
            // The email may have moved to another account since the first attempt.
            if (existing.UserId != user.Id || existing.Purpose != purpose || !existing.IsUsable(now)) return null;
            var prior = ReadCode(existing, now);
            if (prior is null) await db.SaveChangesAsync(ct);
            return prior is null ? null : (prior, existing.ExpiresAt);
        }

        if (await NextIssue(user.Id, purpose, now, ct) > now) return null;

        await Invalidate(user.Id, now, ct, purpose);
        var code = purpose == EmailOtp.ResetPassword ? MailCode.New()
            : RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var expiresAt = now.AddMinutes(10);
        db.Otps.Add(new EmailOtp { UserId = user.Id, Purpose = purpose, DeliveryId = deliveryId, CreatedAt = now,
            ExpiresAt = expiresAt, ProtectedCode = _protector.Protect(code) });
        await db.SaveChangesAsync(ct);
        if (purpose == EmailOtp.ResetPassword) await ReportManyResets(user, now, ct);
        return (code, expiresAt);
    }

    public async Task<bool> Consume(Guid? userId, string purpose, string? input, CancellationToken ct)
    {
        var owner = userId ?? Guid.Empty;
        var code = await db.Otps.Where(x => x.UserId == owner && x.Purpose == purpose && x.InvalidatedAt == null)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        var isReset = purpose == EmailOtp.ResetPassword;
        var entered = isReset ? MailCode.Read(input) : RequestRules.IsOtp(input?.Trim()) ? input!.Trim() : null;
        var filler = new string('0', isReset ? MailCode.Length : 6);
        var dummy = _protector.Protect(filler);
        var candidate = code is not null && code.IsUsable(now) ? ReadCode(code, now) : null;
        var expected = candidate ?? _protector.Unprotect(dummy);
        var matches = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected),
            Encoding.ASCII.GetBytes(entered ?? filler));
        if (code is null || candidate is null)
        {
            if (code?.InvalidatedAt is not null) await db.SaveChangesAsync(ct);
            else await db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
            return false;
        }

        if (entered is not null && matches) code.InvalidatedAt = now;
        else code.Fail(now);
        await db.SaveChangesAsync(ct);
        return entered is not null && matches;
    }

    public Task Invalidate(Guid userId, DateTimeOffset now, CancellationToken ct, string? purpose = null) =>
        db.Otps.Where(x => x.UserId == userId && x.InvalidatedAt == null && (purpose == null || x.Purpose == purpose))
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.InvalidatedAt, now), ct);

    public Task<Guid?> FindResetUser(string normalizedEmail, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(u => u.NormalizedEmail == normalizedEmail && u.IsActive)
            .Select(u => (Guid?)u.Id).SingleOrDefaultAsync(ct);

    public Task<Guid?> FindResetOwner(byte[] hash, CancellationToken ct) =>
        db.ResetTokens.AsNoTracking().Where(t => t.Hash == hash).Select(t => (Guid?)t.UserId).SingleOrDefaultAsync(ct);

    public Task<bool> IsResetTokenActive(byte[] hash, DateTimeOffset now, CancellationToken ct) =>
        db.ResetTokens.AnyAsync(t => t.Hash == hash && t.InvalidatedAt == null && t.ExpiresAt > now, ct);

    public void AddResetToken(Guid userId, byte[] hash, DateTimeOffset expiresAt) =>
        db.ResetTokens.Add(new PasswordResetToken { UserId = userId, Hash = hash, ExpiresAt = expiresAt });

    private string? ReadCode(EmailOtp code, DateTimeOffset now)
    {
        try { return _protector.Unprotect(code.ProtectedCode); }
        catch (CryptographicException)
        {
            code.InvalidatedAt = now;
            logger.LogWarning("An email verification code could not be decrypted and was invalidated.");
            return null;
        }
    }

    private async Task ReportManyResets(User user, DateTimeOffset now, CancellationToken ct)
    {
        var policy = await queries.Policy(ct);
        var issued = await db.Otps.CountAsync(x => x.UserId == user.Id && x.Purpose == EmailOtp.ResetPassword &&
            x.CreatedAt > now.AddDays(-1), ct);
        if (issued >= policy.ResetCodesAlertCount)
            await alerts.Raise(SecurityAlert.ResetCodes,
                $"{NoticeText.Account(user)} đã nhận {issued} mã đặt lại mật khẩu trong 24 giờ.", policy, ct);
    }

    private async Task<DateTimeOffset> NextIssue(Guid userId, string purpose, DateTimeOffset now, CancellationToken ct)
    {
        var recent = await db.Otps.AsNoTracking().Where(x =>
                x.UserId == userId && x.Purpose == purpose && x.CreatedAt > now.AddHours(-1))
            .OrderByDescending(x => x.CreatedAt).Select(x => x.CreatedAt).Take(5).ToArrayAsync(ct);
        if (recent.Length == 0) return now;
        var cooldownEnds = recent[0].AddSeconds(60);
        var hourlyLimitEnds = recent.Length == 5 ? recent[^1].AddHours(1) : now;
        return cooldownEnds > hourlyLimitEnds ? cooldownEnds : hourlyLimitEnds;
    }
}

internal sealed record UserMailRequest(Guid UserId, string TraceId);
