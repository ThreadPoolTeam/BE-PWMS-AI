namespace Authentication.Application.Features.Logout;



public interface ILogout
{
    Task Execute(string? refreshToken, OperationContext actor, CancellationToken ct);
}
