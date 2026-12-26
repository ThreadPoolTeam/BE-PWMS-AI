namespace Authentication.Application.Features.ActivateRole;

internal sealed class ActivateRoleHandler(RoleChanges changes) : IActivateRole
{
    public Task<RoleView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        changes.Execute(id, request.Version, actor, "ROLE_ACTIVATED", request.Reason, (role, _, _) =>
        {
            role.IsActive = true;
            return Task.CompletedTask;
        }, ct);
}
