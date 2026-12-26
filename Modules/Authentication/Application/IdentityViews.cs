using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application;

public sealed record AssignedRole(Guid Id, string Code, string Name, bool IsActive);
public sealed record UserView(Guid Id, string UserName, string Email, string EmployeeCode, string FullName,
    string Department, string? PhoneNumber, bool HasAvatar, bool IsActive, bool MustChangePassword, DateTimeOffset? LockoutEnd,
    string? DeactivationReason, int Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, AssignedRole[] Roles, bool EmailConfirmed, string? InvitationStatus)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Permissions { get; init; }
}

public sealed record TemporaryPasswordResponse(UserView User, string TemporaryPassword);

public sealed record RoleView(Guid Id, string Code, string Name, string? Description, bool IsSystem, bool IsActive,
    int Version, PermissionView[] Permissions);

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
