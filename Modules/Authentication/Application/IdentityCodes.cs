namespace Authentication.Application;

public static class IdentityCodes
{
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string AccountLocked = "ACCOUNT_LOCKED";
    public const string AccountDeactivated = "ACCOUNT_DEACTIVATED";
    public const string TooManyFailures = "TOO_MANY_FAILURES";
    public const string TurnstileFailed = "TURNSTILE_FAILED";
    public const string MfaRequired = "MFA_REQUIRED";
    public const string InvalidLoginStep = "LOGIN_STEP_INVALID";
    public const string InvalidRefresh = "INVALID_REFRESH_TOKEN";
    public const string InvalidReset = "INVALID_RESET_TOKEN";
    public const string LastAdmin = "LAST_ADMIN";
    public const string RefreshAlreadyRotated = "REFRESH_ALREADY_ROTATED";
    public const string PasswordPolicy = "PASSWORD_POLICY";
    public const string PasswordReused = "PASSWORD_REUSED";
    public const string EmailVerificationRequired = "EMAIL_VERIFICATION_REQUIRED";
    public const string InvalidCurrentPassword = "INVALID_CURRENT_PASSWORD";
    public const string InvalidRole = "INVALID_ROLE";
    public const string InvalidPermission = "INVALID_PERMISSION";
    public const string SelfDeactivation = "SELF_DEACTIVATION";
    public const string SystemRole = "SYSTEM_ROLE";
    public const string OtpInvalid = "OTP_INVALID_OR_EXPIRED";
    public const string InvitationUnavailable = "INVITATION_UNAVAILABLE";
    public const string InvalidAvatar = "INVALID_AVATAR";
    public const string InvalidSpreadsheet = "INVALID_SPREADSHEET";
    public const string ImportRowsInvalid = "IMPORT_ROWS_INVALID";
    public const string BootstrapExists = "ADMIN_ALREADY_EXISTS";
}
