using FluentValidation;

namespace BuildingBlocks.Web;

public sealed record PagingRequest(int Page = 1, int PageSize = 25)
{
    public const int MaxPage = 1_000_000;
    public const int MaxPageSize = 200;
}

internal sealed class PagingRequestValidator : AbstractValidator<PagingRequest>
{
    public PagingRequestValidator()
    {
        RuleFor(r => r.Page).PageNumber();
        RuleFor(r => r.PageSize).PageSize();
    }
}
