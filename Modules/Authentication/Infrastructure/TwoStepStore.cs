using System.Security.Cryptography;
using System.Text;
using Authentication.Application;
using Authentication.Application.Features.GetTwoStep;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pwms.Persistence.Outbox;

namespace Authentication.Infrastructure;

internal sealed class TwoStepStore(IdentityDbContext db, IDataProtectionProvider protection, IOutbox outbox,
    ILogger<TwoStepStore> logger) : ITwoStepStore
{
    public const string CodeRequested = "LOGIN_CODE_REQUESTED";
    private const int CodesPerHour = 5;
    private const int MaxListedDevices = 100;
    private readonly IDataProtector _codes = protection.CreateProtector("PWMS.LoginCode.v1");
    private readonly IDataProtector _secrets = protection.CreateProtector("PWMS.AuthenticatorSecret.v1");

    public Task<bool> HasApp(Guid userId, CancellationToken ct) => db.AuthenticatorApps.AnyAsync(a => a.UserId == userId, ct);

    public Task<bool> IsTrusted(Guid userId, string[] tokens, DateTimeOffset now, CancellationToken ct)
    {
        var hashes = tokens.Where(Secrets.IsToken).Select(Secrets.HashToken).ToArray();
        return db.TrustedDevices.AnyAsync(d => d.UserId == userId && hashes.Contains(d.Hash) && d.ExpiresAt > now, ct);
    }

    public string Trust(Guid userId, string? userAgent, DateTimeOffset now)
    {
        var token = Secrets.Token();
        db.TrustedDevices.Add(new TrustedDevice
        {
            UserId = userId, Hash = Secrets.HashToken(token), UserAgent = userAgent, CreatedAt = now, ExpiresAt = now + TrustedDevice.Lifetime
        });
        return token;
    }

    public Task<TrustedDeviceView[]> ListDevices(Guid userId, string[] tokens, DateTimeOffset now, CancellationToken ct)
    {
        var hashes = tokens.Where(Secrets.IsToken).Select(Secrets.HashToken).ToArray();
        return db.TrustedDevices.Where(d => d.UserId == userId && d.ExpiresAt > now)
            .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).Take(MaxListedDevices)
            .Select(d => new TrustedDeviceView(d.Id, d.CreatedAt, d.ExpiresAt, d.UserAgent, hashes.Contains(d.Hash))).ToArrayAsync(ct);
    }

    public Task<int> ForgetDevices(Guid userId, Guid? id, CancellationToken ct) =>
        db.TrustedDevices.Where(d => d.UserId == userId && (id == null || d.Id == id)).ExecuteDeleteAsync(ct);

    public (string Token, LoginChallenge Challenge) Open(Guid userId, string method, DateTimeOffset now)
    {
        var token = Secrets.Token();
        var challenge = new LoginChallenge
        {
            UserId = userId, Hash = Secrets.HashToken(token), Method = method, CreatedAt = now, ExpiresAt = now + LoginChallenge.Lifetime
        };
        db.LoginChallenges.Add(challenge);
        return (token, challenge);
    }

    public Task<Guid?> FindOwner(string token, CancellationToken ct)
    {
        var hash = Secrets.HashToken(token);
        return db.LoginChallenges.AsNoTracking().Where(c => c.Hash == hash).Select(c => (Guid?)c.UserId).SingleOrDefaultAsync(ct);
    }

    public async Task<LoginChallenge?> Find(string? token, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        if (!Secrets.IsToken(token)) return null;
        var hash = Secrets.HashToken(token!);
        var challenge = await db.LoginChallenges.SingleOrDefaultAsync(c => c.Hash == hash && c.UserId == userId, ct);
        return challenge?.IsOpen(now) == true ? challenge : null;
    }

    public async Task<int?> SendCode(LoginChallenge challenge, OperationContext actor, DateTimeOffset now, CancellationToken ct)
    {
        var id = challenge.UserId.ToString();
        var since = now.AddHours(-1);
        var recent = await db.Database.SqlQuery<DateTimeOffset>($"""
            SELECT created_at AS "Value" FROM infra.outbox
            WHERE destination = 'MAIL' AND event_type = 'LOGIN_CODE_REQUESTED' AND created_at > {since} AND payload->>'userId' = {id}
            ORDER BY created_at DESC LIMIT {CodesPerHour}
            """).ToArrayAsync(ct);
        var next = recent.Length == 0 ? now : recent[0].AddSeconds(60);
        if (recent.Length == CodesPerHour && recent[^1].AddHours(1) > next) next = recent[^1].AddHours(1);
        if (next > now) return (int)Math.Ceiling((next - now).TotalSeconds);

        challenge.ProtectedCode = _codes.Protect(MailCode.New());
        challenge.CodeExpiresAt = challenge.ExpiresAt;
        await outbox.AddAsync(Guid.CreateVersion7(), OutboxDestination.Mail, CodeRequested,
            new LoginCodeMessage(challenge.UserId, challenge.Id, actor.TraceId), ct);
        return null;
    }

    public string? ReadCode(LoginChallenge challenge, DateTimeOffset now) =>
        challenge.IsOpen(now) && challenge.CodeExpiresAt > now ? Unprotect(_codes, challenge.ProtectedCode) : null;

    public bool AcceptsEmailCode(LoginChallenge challenge, string? input, DateTimeOffset now) =>
        MailCode.Read(input) is { } entered && ReadCode(challenge, now) is { } expected &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(entered), Encoding.ASCII.GetBytes(expected));

    public async Task<bool> AcceptsApp(Guid userId, string? input, DateTimeOffset now, CancellationToken ct)
    {
        var code = input?.Trim();
        if (Totp.IsCode(code))
        {
            // The caller holds the lock on the account, so two requests cannot use the same code.
            var app = await db.AuthenticatorApps.SingleOrDefaultAsync(a => a.UserId == userId, ct);
            if (app is null || Unprotect(_secrets, app.ProtectedSecret) is not { } secret ||
                Totp.Match(secret, code!, now, app.LastUsedStep) is not { } step) return false;
            app.LastUsedStep = step;
            await db.SaveChangesAsync(ct);
            return true;
        }

        if (MailCode.Read(code, RecoveryCode.Length) is not { } recovery) return false;
        var hash = HashRecovery(userId, recovery);
        return await db.RecoveryCodes.Where(c => c.UserId == userId && c.Hash == hash && c.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedAt, now), ct) == 1;
    }

    public string PrepareSecret(LoginChallenge challenge)
    {
        if (Unprotect(_secrets, challenge.ProtectedSecret) is { } existing) return existing;
        var secret = Totp.NewSecret();
        challenge.ProtectedSecret = _secrets.Protect(secret);
        return secret;
    }

    public async Task<string[]?> LinkApp(LoginChallenge challenge, string? input, DateTimeOffset now, CancellationToken ct)
    {
        var code = input?.Trim();
        if (!Totp.IsCode(code) || Unprotect(_secrets, challenge.ProtectedSecret) is not { } secret ||
            Totp.Match(secret, code!, now, null) is not { } step) return null;

        db.AuthenticatorApps.Add(new AuthenticatorApp
        {
            UserId = challenge.UserId, ProtectedSecret = challenge.ProtectedSecret!, LastUsedStep = step, CreatedAt = now
        });
        challenge.ProtectedSecret = null;
        return await ReplaceRecoveryCodes(challenge.UserId, ct);
    }

    public Task<AuthenticatorApp?> FindApp(Guid userId, CancellationToken ct) =>
        db.AuthenticatorApps.SingleOrDefaultAsync(a => a.UserId == userId, ct);

    public Task<int> CountRecoveryCodes(Guid userId, CancellationToken ct) =>
        db.RecoveryCodes.CountAsync(c => c.UserId == userId && c.UsedAt == null, ct);

    public async Task<string[]> ReplaceRecoveryCodes(Guid userId, CancellationToken ct)
    {
        await db.RecoveryCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
        var recovery = Enumerable.Range(0, RecoveryCode.Count).Select(_ => MailCode.New(RecoveryCode.Length)).ToArray();
        db.RecoveryCodes.AddRange(recovery.Select(item => new RecoveryCode { UserId = userId, Hash = HashRecovery(userId, item) }));
        await db.SaveChangesAsync(ct);
        return [.. recovery.Select(MailCode.Show)];
    }

    public async Task<bool> RemoveApp(Guid userId, CancellationToken ct)
    {
        await db.RecoveryCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
        return await db.AuthenticatorApps.Where(a => a.UserId == userId).ExecuteDeleteAsync(ct) > 0;
    }

    public async Task Forget(Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        await db.TrustedDevices.Where(d => d.UserId == userId).ExecuteDeleteAsync(ct);
        await db.LoginChallenges.Where(c => c.UserId == userId && c.FinishedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.FinishedAt, now), ct);
    }

    private static byte[] HashRecovery(Guid userId, string code) => Secrets.HashToken($"{userId}:{code}");

    private string? Unprotect(IDataProtector protector, string? value)
    {
        if (value is null) return null;
        try { return protector.Unprotect(value); }
        catch (CryptographicException)
        {
            logger.LogError("Two-step login data could not be decrypted. Check that the Data Protection keys were not replaced.");
            return null;
        }
    }
}

internal sealed record LoginCodeMessage(Guid UserId, Guid ChallengeId, string TraceId);
