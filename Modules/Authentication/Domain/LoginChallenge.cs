namespace Authentication.Domain;

/// <summary>A login whose password was correct and that still waits for its second step. It is not a session.</summary>
internal sealed class LoginChallenge
{
    public const string Email = "EMAIL";
    public const string App = "APP";
    public const string AppSetup = "APP_SETUP";
    public const int MaxFailures = 5;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public required byte[] Hash { get; init; }
    public required string Method { get; init; }
    public string? ProtectedCode { get; set; }
    public DateTimeOffset? CodeExpiresAt { get; set; }
    public DateTimeOffset? EmailVerifiedAt { get; set; }
    public string? ProtectedSecret { get; set; }
    public int FailedAttempts { get; private set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? FinishedAt { get; private set; }

    public bool IsOpen(DateTimeOffset now) => FinishedAt is null && ExpiresAt > now && FailedAttempts < MaxFailures;

    public void Finish(DateTimeOffset now) => FinishedAt = now;

    public void Fail(DateTimeOffset now)
    {
        FailedAttempts++;
        if (FailedAttempts >= MaxFailures) FinishedAt = now;
    }
}
