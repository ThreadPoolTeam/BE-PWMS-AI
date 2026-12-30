using FluentValidation;

namespace Authentication.Application.Features.ListUsers;

public sealed record UserFilter(string? Search = null, Guid[]? RoleId = null, bool? IsActive = null,
    bool? IsActivated = null, bool? IsLocked = null, string? Department = null,
    string[]? Departments = null, string? Sort = null, int Page = 1, int PageSize = 25);

public interface IListUsers
{
    Task<PageResult<UserView>> Execute(UserFilter filter, CancellationToken ct);
}

internal sealed class ListUsersValidator : AbstractValidator<UserFilter>
{
    public ListUsersValidator()
    {
        RuleFor(r => r.Search).Text(254, required: false);
        RuleFor(r => r.Department).Text(100, required: false);
        RuleFor(r => r.RoleId).Choices();
        RuleFor(r => r.Departments).Choices();
        RuleFor(r => r.Sort).SortedBy("employeeCode", "fullName", "department", "createdAt");
        RuleFor(r => r.Page).PageNumber();
        RuleFor(r => r.PageSize).PageSize();
    }
}
