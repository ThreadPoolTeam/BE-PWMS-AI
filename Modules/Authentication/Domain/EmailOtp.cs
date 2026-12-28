namespace Authentication.Domain;

internal sealed class EmailOtp
{
    public const string VerifyEmail = "VERIFY_EMAIL";
    public const string ResetPassword = "RESET_PASSWORD";

    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public Guid DeliveryId { get; init; }
    public required string Purpose { get; init; }
    public required string ProtectedCode { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? InvalidatedAt { get; set; }

    public bool IsUsable(DateTimeOffset now) => InvalidatedAt is null && ExpiresAt > now && FailedAttempts < 5;

    public void Fail(DateTimeOffset now)
    {
        FailedAttempts++;
        if (FailedAttempts >= 5) InvalidatedAt = now;
    }
}
