using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application;

public sealed record AssignedRole(Guid Id, string Code, string Name, bool IsActive);
public sealed record UserView(Guid Id, string Email, string EmployeeCode, string FullName,
    string Department, string? PhoneNumber, bool HasAvatar, bool IsActive, bool IsActivated, DateTimeOffset? LockoutEnd,
    string? DeactivationReason, int Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, AssignedRole[] Roles, bool EmailConfirmed, string? InvitationStatus,
    bool HasAuthenticatorApp)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Permissions { get; init; }
}

public sealed record RoleView(Guid Id, string Code, string Name, string? Description, bool IsSystem, bool IsActive,
    int Version, PermissionView[] Permissions)
{
    // Only the role list fills these in, so that they stay out of the audit snapshots.
    // Members are left out for a reader who may not manage accounts, and empty when nobody holds the role.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MemberCount { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RoleMember[]? Members { get; init; }
}

public sealed record RoleMember(Guid Id, string FullName, bool HasAvatar);

public sealed record PermissionView(Guid Id, string Code, string Group, string Name);

public sealed record SettingView(int Version, SecurityPolicy Value, string Reason, Guid? ChangedBy, DateTimeOffset ChangedAt);
public sealed record ReasonedChange(int Version, string Reason);

internal sealed class ReasonedChangeValidator : AbstractValidator<ReasonedChange>
{
    public ReasonedChangeValidator()
    {
        RuleFor(r => r.Version).Version();
        RuleFor(r => r.Reason).Text(500);
    }
}
