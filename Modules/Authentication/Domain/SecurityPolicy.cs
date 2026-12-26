namespace Authentication.Domain;

public sealed record SecurityPolicy(
    int PasswordMinLength, int PasswordHistoryCount, int FailedLoginLimit, int FailedLoginWindowMinutes,
    int LockoutMinutes, int SessionIdleMinutes, int SessionMaxHours)
{
    public const int PasswordMaxLength = 128;

    public bool AcceptsPassword(string password, string userName) =>
        password.Length >= PasswordMinLength && password.Length <= PasswordMaxLength &&
        password.Any(char.IsLetter) && password.Any(char.IsDigit) &&
        !password.Normalize().Contains(userName.Normalize(), StringComparison.OrdinalIgnoreCase);
}
