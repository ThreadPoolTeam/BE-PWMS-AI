namespace Authentication.Domain;

internal sealed class AuthenticatorApp
{
    public Guid UserId { get; init; }
    public required string ProtectedSecret { get; init; }
    public long? LastUsedStep { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
}

internal sealed class RecoveryCode
{
    public const int Length = 12;
    public const int Count = 10;

    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public required byte[] Hash { get; init; }
    public DateTimeOffset? UsedAt { get; set; }
}

/// <summary>A browser where the owner already entered an emailed code. Staff share computers, so it belongs to one account.</summary>
internal sealed class TrustedDevice
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public required byte[] Hash { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}
