namespace Authentication.Application.Features.RevokeSession;

public interface IRevokeSession
{
    Task Execute(Guid id, OperationContext actor, CancellationToken ct);
}
