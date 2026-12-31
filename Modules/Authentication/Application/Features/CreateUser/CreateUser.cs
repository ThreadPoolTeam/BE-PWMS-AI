using FluentValidation;

namespace Authentication.Application.Features.CreateUser;

public sealed record CreateUserRequest(string Email, string EmployeeCode, string FullName,
    string Department, string? PhoneNumber, Guid[] RoleIds, bool IsActive = true);

public interface ICreateUser
{
    Task<UserView> Execute(CreateUserRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class CreateUserValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserValidator()
    {
        RuleFor(r => r.Email).Email();
        RuleFor(r => r.EmployeeCode).EmployeeCode();
        RuleFor(r => r.FullName).PersonName();
        RuleFor(r => r.Department).Department();
        RuleFor(r => r.PhoneNumber).Phone();
        RuleFor(r => r.RoleIds).Ids(required: true);
    }
}
