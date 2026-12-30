using FluentValidation;

namespace Authentication.Application.Features.ListRoles;

public sealed record RoleFilter(string? Search = null, bool? IsActive = null, bool? IsSystem = null,
    Guid[]? PermissionId = null, string? Sort = null, int Page = 1, int PageSize = 25);

public interface IListRoles
{
    Task<PageResult<RoleView>> Execute(RoleFilter filter, OperationContext actor, CancellationToken ct);
}

internal sealed class ListRolesValidator : AbstractValidator<RoleFilter>
{
    public ListRolesValidator()
    {
        RuleFor(r => r.Search).Text(100, required: false);
        RuleFor(r => r.PermissionId).Choices();
        RuleFor(r => r.Sort).SortedBy("code", "name", "memberCount");
        RuleFor(r => r.Page).PageNumber();
        RuleFor(r => r.PageSize).PageSize();
    }
}
