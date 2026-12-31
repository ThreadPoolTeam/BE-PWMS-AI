namespace Authentication.Domain;

/// <summary>Something administrators are told by mail. Rows without a send time wait for the next summary.</summary>
internal sealed class SecurityAlert
{
    public const string AccountsLocked = "ACCOUNTS_LOCKED";
    public const string AddressBlocked = "ADDRESS_BLOCKED";
    public const string ResetCodes = "RESET_CODES";
    public const string PermissionsChanged = "PERMISSIONS_CHANGED";
    public const string SettingsChanged = "SETTINGS_CHANGED";
    public const string TwoStepReset = "TWO_STEP_RESET";
    public const string Turnstile = "TURNSTILE";

    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Type { get; init; }
    public required string Detail { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public DateTimeOffset? SentAt { get; set; }

    // Someone who took over an administrator account must not be able to hide these in a later summary.
    public static bool IsGrouped(string type) => type is not (PermissionsChanged or SettingsChanged or TwoStepReset);
}
