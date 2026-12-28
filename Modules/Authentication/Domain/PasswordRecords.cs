namespace Authentication.Domain;

internal sealed record PasswordHistory(Guid Id, Guid UserId, string PasswordHash, DateTimeOffset CreatedAt);

internal sealed class PasswordResetToken
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public required byte[] Hash { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? InvalidatedAt { get; set; }
}

internal sealed record Setting(Guid Id, string Key, int Version, string ValueJson, string Reason,
    Guid? ChangedBy, DateTimeOffset ChangedAt);
