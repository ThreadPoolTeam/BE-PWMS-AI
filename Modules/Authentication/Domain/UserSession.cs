namespace Authentication.Domain;

internal sealed class UserSession
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? EmailVerifiedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? RevocationReason { get; private set; }
    public string? Ip { get; init; }
    public string? UserAgent { get; init; }
    public DateTimeOffset[] FailedPasswordChangeTimes { get; set; } = [];

    public bool IsEmailVerified(User user) =>
        IsEmailVerified(user.EmailConfirmed, user.MustChangePassword, user.TemporaryPasswordExpiresAt, EmailVerifiedAt);

    public static bool IsEmailVerified(bool emailConfirmed, bool mustChangePassword, DateTimeOffset? temporaryExpiresAt,
        DateTimeOffset? emailVerifiedAt) =>
        emailConfirmed && (!mustChangePassword || temporaryExpiresAt is null || emailVerifiedAt is not null);

    public void ConfirmEmail(DateTimeOffset now) => EmailVerifiedAt = now;

    public void Revoke(DateTimeOffset now, string reason)
    {
        RevokedAt = now;
        RevocationReason = reason;
    }
}

public enum RefreshDecision { Rotate, Invalid, AlreadyRotated, Reused }

public sealed class RefreshToken
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid SessionId { get; init; }
    public required byte[] Hash { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? UsedAt { get; private set; }
    public Guid? ReplacedById { get; private set; }

    public RefreshDecision Decide(DateTimeOffset now)
    {
        if (UsedAt is { } usedAt)
            return now - usedAt <= TimeSpan.FromSeconds(10) ? RefreshDecision.AlreadyRotated : RefreshDecision.Reused;
        return ExpiresAt > now ? RefreshDecision.Rotate : RefreshDecision.Invalid;
    }

    public void Rotate(DateTimeOffset now, Guid replacementId)
    {
        UsedAt = now;
        ReplacedById = replacementId;
    }
}
