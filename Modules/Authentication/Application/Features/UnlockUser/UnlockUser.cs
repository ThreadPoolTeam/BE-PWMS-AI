namespace Authentication.Application.Features.UnlockUser;

public interface IUnlockUser
{
    Task<UserView> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct);
}
