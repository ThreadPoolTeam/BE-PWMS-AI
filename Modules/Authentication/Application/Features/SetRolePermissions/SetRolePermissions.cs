using FluentValidation;

namespace Authentication.Application.Features.SetRolePermissions;

public sealed record SetRolePermissionsRequest(int Version, Guid[] PermissionIds);

public interface ISetRolePermissions
{
    Task<RoleView> Execute(Guid id, SetRolePermissionsRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class SetRolePermissionsValidator : AbstractValidator<SetRolePermissionsRequest>
{
    public SetRolePermissionsValidator()
    {
        RuleFor(r => r.Version).Version();
        RuleFor(r => r.PermissionIds).Ids(required: false);
    }
}
