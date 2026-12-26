namespace Authentication.Application.Features.ListSessions;

internal sealed class ListSessionsHandler(IIdentitySessions sessions) : IListSessions
{
    public Task<PageResult<SessionView>> Execute(int page, int pageSize, OperationContext actor, CancellationToken ct) =>
        sessions.List(actor.UserId!.Value, actor.SessionId, page, pageSize, ct);
}
