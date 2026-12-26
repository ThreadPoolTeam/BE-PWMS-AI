namespace Authentication.Application.Features.GetUser;

public interface IGetUser
{
    Task<UserView> Execute(Guid id, CancellationToken ct);
}
