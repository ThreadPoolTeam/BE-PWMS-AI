using FluentValidation;

namespace Authentication.Application.Features.ListSecurityRevisions;

public sealed record RevisionFilter(string? Search = null, DateTimeOffset? From = null, DateTimeOffset? To = null,
    string? Sort = null, int Page = 1, int PageSize = 25);

public interface IListSecurityRevisions
{
    Task<PageResult<SettingView>> Execute(RevisionFilter filter, CancellationToken ct);
}

internal sealed class ListSecurityRevisionsValidator : AbstractValidator<RevisionFilter>
{
    public ListSecurityRevisionsValidator()
    {
        RuleFor(r => r.Search).Text(500, required: false);
        RuleFor(r => r.To).NotBefore(r => r.From);
        RuleFor(r => r.Sort).SortedBy("version");
        RuleFor(r => r.Page).PageNumber();
        RuleFor(r => r.PageSize).PageSize();
    }
}
