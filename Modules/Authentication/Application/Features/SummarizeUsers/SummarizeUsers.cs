using FluentValidation;

namespace Authentication.Application.Features.SummarizeUsers;

public sealed record UserSummaryFilter(string? Search = null, Guid[]? RoleId = null, string? Department = null,
    string[]? Departments = null);

/// <summary>Every account is in exactly one state: deactivated first, then locked, then waiting for activation.</summary>
public sealed record UserSummary(int Total, int Active, int Invited, int Locked, int Inactive);

public interface ISummarizeUsers
{
    Task<UserSummary> Execute(UserSummaryFilter filter, CancellationToken ct);
}

internal sealed class SummarizeUsersValidator : AbstractValidator<UserSummaryFilter>
{
    public SummarizeUsersValidator()
    {
        RuleFor(r => r.Search).Text(254, required: false);
        RuleFor(r => r.Department).Text(100, required: false);
        RuleFor(r => r.RoleId).Choices();
        RuleFor(r => r.Departments).Choices();
    }
}
