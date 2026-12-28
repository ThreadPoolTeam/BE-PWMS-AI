namespace Authentication.Application.Features.DeleteAvatar;

public interface IDeleteAvatar
{
    Task Execute(OperationContext actor, CancellationToken ct);
}
