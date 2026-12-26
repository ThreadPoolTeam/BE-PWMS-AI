namespace Authentication.Application.Features.DeactivateUser;

public interface IDeactivateUser
{
    Task<UserView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct);
}
