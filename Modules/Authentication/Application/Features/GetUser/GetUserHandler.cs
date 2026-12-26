namespace Authentication.Application.Features.GetUser;

internal sealed class GetUserHandler(IUserDirectory directory) : IGetUser
{
    public Task<UserView> Execute(Guid id, CancellationToken ct) => directory.Get(id, ct);
}
