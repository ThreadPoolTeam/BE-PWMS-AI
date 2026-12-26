using BuildingBlocks.Exceptions;

namespace Authentication.Application.Features.DeactivateRole;

internal sealed class DeactivateRoleHandler(RoleChanges changes) : IDeactivateRole
{
    public Task<RoleView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        changes.Execute(id, request.Version, actor, "ROLE_DEACTIVATED", request.Reason, (role, _, _) =>
        {
            if (role.IsSystem) throw new AppException(409, IdentityCodes.SystemRole, "Không thể ngưng vai trò hệ thống");
            role.IsActive = false;
            return Task.CompletedTask;
        }, ct);
}
