namespace Authentication.Application.Features.ListSessions;

public sealed record SessionView(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    DateTimeOffset? IdleExpiresAt, DateTimeOffset? RevokedAt, string? Ip, string? UserAgent, bool IsCurrent);

public interface IListSessions
{
    Task<PageResult<SessionView>> Execute(int page, int pageSize, OperationContext actor, CancellationToken ct);
}
