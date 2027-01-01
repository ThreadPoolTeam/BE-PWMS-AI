namespace Authentication.Domain;

/// <summary>Failed logins of something that has no account row: an address nobody registered, or an IP.</summary>
internal sealed class LoginFailure
{
    public const string UnknownEmail = "EMAIL";
    public const string Address = "IP";

    public required string Kind { get; init; }
    public required byte[] KeyHash { get; init; }
    public DateTimeOffset[] FailureTimes { get; set; } = [];
    public DateTimeOffset? BlockedUntil { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Same rule as <see cref="User.RecordFailedLogin"/>, so a caller cannot tell the two apart.</summary>
    public bool Record(DateTimeOffset now, TimeSpan window, int limit, TimeSpan block)
    {
        UpdatedAt = now;
        FailureTimes = [.. FailureTimes.Where(t => t > now - window), now];
        if (FailureTimes.Length < limit) return false;

        FailureTimes = [];
        BlockedUntil = now + block;
        return true;
    }
}
