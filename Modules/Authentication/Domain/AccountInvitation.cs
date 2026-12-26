namespace Authentication.Domain;

internal sealed class AccountInvitation
{
    public const string Pending = "PENDING";
    public const string Sent = "SENT";
    public const string Failed = "FAILED";

    public Guid UserId { get; init; }
    public Guid? ImportId { get; init; }
    public bool ReplacesEmail { get; set; }
    public Guid DeliveryId { get; set; }
    public string Status { get; set; } = Pending;
    public int Attempts { get; set; }
    public DateTimeOffset QueuedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
}

internal sealed record UserImport(Guid Id, Guid CreatedBy, int Total, DateTimeOffset CreatedAt);
