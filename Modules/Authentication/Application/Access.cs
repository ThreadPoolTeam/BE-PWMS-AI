using Audit.Abstractions;

namespace Authentication.Application;

public static class Access
{
    public const string SignedIn = "SignedIn";
    public const string ReadRoles = "ReadRoles";
    public const string UserManage = "USER_MANAGE";
    public const string RoleManage = "ROLE_MANAGE";
    public const string ConfigManage = "CONFIG_MANAGE";
    public const string SystemAdmin = "SYSTEM_ADMIN";

    // Every permission that protects administration must be listed: account rules treat any other as a business permission.
    public static readonly IReadOnlyList<string> AdministrativePermissions =
        [UserManage, RoleManage, ConfigManage, AuditPermission.View];

    public const string PermissionClaim = "pwms.permission";
    public const string SessionClaim = "pwms.session";
    public const string EmailVerificationClaim = "pwms.email-verification";
}

public sealed record OperationContext(
    Guid? UserId, Guid? SessionId, string? Name, string? Ip, string? UserAgent, string TraceId);

public sealed record SessionGrant(
    Guid UserId, Guid SessionId, string RefreshToken, DateTimeOffset AccessExpiresAt, DateTimeOffset RefreshExpiresAt,
    bool EmailConfirmed);

public sealed record SessionIdentity(
    Guid UserId, Guid SessionId, string Name, string[] Permissions, bool EmailConfirmed);

public sealed record PageResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize);
