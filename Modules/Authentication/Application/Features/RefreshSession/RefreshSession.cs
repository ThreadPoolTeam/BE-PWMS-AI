namespace Authentication.Application.Features.RefreshSession;

public sealed record RefreshResponse(bool MustChangePassword, bool EmailConfirmed, DateTimeOffset AccessExpiresAt);

public interface IRefreshSession
{
    Task<SessionGrant> Execute(string? token, OperationContext actor, CancellationToken ct);
}
