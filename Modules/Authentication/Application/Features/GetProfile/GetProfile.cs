namespace Authentication.Application.Features.GetProfile;

public interface IGetProfile
{
    Task<UserView> Execute(OperationContext actor, CancellationToken ct);
}
