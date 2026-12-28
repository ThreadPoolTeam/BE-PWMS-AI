namespace Authentication.Application.Features.GetRole;

public interface IGetRole
{
    Task<RoleView> Execute(Guid id, CancellationToken ct);
}
