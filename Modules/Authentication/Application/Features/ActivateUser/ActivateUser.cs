namespace Authentication.Application.Features.ActivateUser;

public interface IActivateUser
{
    Task<UserView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct);
}
