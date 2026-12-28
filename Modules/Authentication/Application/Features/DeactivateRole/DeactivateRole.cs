namespace Authentication.Application.Features.DeactivateRole;

public interface IDeactivateRole
{
    Task<RoleView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct);
}
