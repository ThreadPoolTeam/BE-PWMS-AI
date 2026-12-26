namespace Authentication.Application.Features.ActivateRole;

public interface IActivateRole
{
    Task<RoleView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct);
}
