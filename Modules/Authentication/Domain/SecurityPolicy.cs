namespace Authentication.Domain;

// The parameters with a default were added later. Stored revisions do not have them, so the default applies to those.
public sealed record SecurityPolicy(
    int PasswordMinLength, int PasswordHistoryCount, int FailedLoginLimit, int FailedLoginWindowMinutes,
    int LockoutMinutes, int SessionIdleMinutes, int SessionMaxHours,
    int IpFailedLoginLimit = 100, int IpFailedLoginLimitWithoutTurnstile = 30, int IpBlockMinutes = 15,
    bool SkipTurnstile = false, int LockedAccountsAlertCount = 5, int LockedAccountsAlertWindowMinutes = 15,
    int ResetCodesAlertCount = 10, int AlertGroupingMinutes = 30)
{
    public const int PasswordMaxLength = 128;
    private const int MinCheckedMailboxLength = 4;

    public bool AcceptsPassword(string password, string email) =>
        password.Length >= PasswordMinLength && password.Length <= PasswordMaxLength &&
        password.Any(char.IsLetter) && password.Any(char.IsDigit) &&
        !ContainsMailbox(password, email[..email.IndexOf('@')]) && !CommonPasswords.Contains(password);

    // A very short mailbox name would reject almost every password.
    private static bool ContainsMailbox(string password, string mailbox) => mailbox.Length >= MinCheckedMailboxLength &&
        password.Normalize().Contains(mailbox, StringComparison.OrdinalIgnoreCase);
}
