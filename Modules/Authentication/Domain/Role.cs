using Microsoft.AspNetCore.Identity;

namespace Authentication.Domain;

internal sealed class Role : IdentityRole<Guid>
{
    public required string Code { get; init; }
    public string? Description { get; set; }
    public bool IsSystem { get; init; }
    public bool IsActive { get; set; } = true;
    public int Version { get; set; } = 1;
}

internal sealed record UserRole(Guid UserId, Guid RoleId);
internal sealed record RolePermission(Guid RoleId, Guid PermissionId);
internal sealed record Permission(Guid Id, string Code, string Group, string Name);
