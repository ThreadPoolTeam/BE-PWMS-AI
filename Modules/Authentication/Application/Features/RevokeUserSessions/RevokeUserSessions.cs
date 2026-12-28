namespace Authentication.Application.Features.RevokeUserSessions;

public interface IRevokeUserSessions
{
    Task Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct);
}
