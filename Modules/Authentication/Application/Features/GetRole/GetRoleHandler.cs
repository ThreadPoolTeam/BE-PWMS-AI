namespace Authentication.Application.Features.GetRole;

internal sealed class GetRoleHandler(IRoleDirectory directory) : IGetRole
{
    public Task<RoleView> Execute(Guid id, CancellationToken ct) => directory.Get(id, ct);
}
