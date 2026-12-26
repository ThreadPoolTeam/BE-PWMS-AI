namespace Authentication.Application;

public static class Access
{
    public const string SignedIn = "SignedIn";
    public const string ReadRoles = "ReadRoles";
    public const string UserManage = "USER_MANAGE";
    public const string RoleManage = "ROLE_MANAGE";
    public const string ConfigManage = "CONFIG_MANAGE";
    public const string SystemAdmin = "SYSTEM_ADMIN";
    public const string PermissionClaim = "pwms.permission";
    public const string SessionClaim = "pwms.session";
    public const string EmailVerificationClaim = "pwms.email-verification";
    public const string PasswordChangeClaim = "pwms.password-change";
}

public sealed record OperationContext(
    Guid? UserId, Guid? SessionId, string? Name, string? Ip, string? UserAgent, string TraceId, bool EmailVerified = true);

public sealed record SessionGrant(
    Guid UserId, Guid SessionId, string RefreshToken, DateTimeOffset AccessExpiresAt, DateTimeOffset RefreshExpiresAt,
    bool MustChangePassword, bool EmailConfirmed);

public sealed record SessionIdentity(
    Guid UserId, Guid SessionId, string Name, bool MustChangePassword, string[] Permissions, bool EmailConfirmed);

public sealed record PageResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize);
