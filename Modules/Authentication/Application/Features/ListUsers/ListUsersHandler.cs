namespace Authentication.Application.Features.ListUsers;

internal sealed class ListUsersHandler(IUserDirectory directory) : IListUsers
{
    public Task<PageResult<UserView>> Execute(UserFilter filter, CancellationToken ct) => directory.Search(filter, ct);
}
