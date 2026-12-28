namespace Authentication.Domain;

public sealed record SecurityPolicy(
    int PasswordMinLength, int PasswordHistoryCount, int FailedLoginLimit, int FailedLoginWindowMinutes,
    int LockoutMinutes, int SessionIdleMinutes, int SessionMaxHours)
{
    public const int PasswordMaxLength = 128;
    private const int MinCheckedMailboxLength = 4;

    public bool AcceptsPassword(string password, string email) =>
        password.Length >= PasswordMinLength && password.Length <= PasswordMaxLength &&
        password.Any(char.IsLetter) && password.Any(char.IsDigit) &&
        !ContainsMailbox(password, email[..email.IndexOf('@')]);

    // A very short mailbox name would reject almost every password.
    private static bool ContainsMailbox(string password, string mailbox) => mailbox.Length >= MinCheckedMailboxLength &&
        password.Normalize().Contains(mailbox, StringComparison.OrdinalIgnoreCase);
}
