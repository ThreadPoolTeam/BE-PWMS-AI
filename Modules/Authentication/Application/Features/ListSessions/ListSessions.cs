using FluentValidation;

namespace Authentication.Application.Features.ListSessions;

public sealed record SessionFilter(string? Search = null, bool? IsActive = null, DateTimeOffset? From = null,
    DateTimeOffset? To = null, int Page = 1, int PageSize = 25);

public sealed record SessionView(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    DateTimeOffset? IdleExpiresAt, DateTimeOffset? RevokedAt, string? Ip, string? UserAgent, bool IsCurrent);

public interface IListSessions
{
    Task<PageResult<SessionView>> Execute(SessionFilter filter, OperationContext actor, CancellationToken ct);
}

internal sealed class ListSessionsValidator : AbstractValidator<SessionFilter>
{
    public ListSessionsValidator()
    {
        RuleFor(r => r.Search).Text(100, required: false);
        RuleFor(r => r.To).NotBefore(r => r.From);
        RuleFor(r => r.Page).PageNumber();
        RuleFor(r => r.PageSize).PageSize();
    }
}
