using FluentValidation;

namespace Authentication.Application.Features.CreateUser;

public sealed record CreateUserRequest(string UserName, string Email, string EmployeeCode, string FullName,
    string Department, string? PhoneNumber, Guid[] RoleIds, bool IsActive = true);

public interface ICreateUser
{
    Task<UserView> Execute(CreateUserRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class CreateUserValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserValidator()
    {
        RuleFor(r => r.UserName).Identifier(64);
        RuleFor(r => r.Email).Email();
        RuleFor(r => r.EmployeeCode).Identifier(32);
        RuleFor(r => r.FullName).Text(150);
        RuleFor(r => r.Department).Text(100);
        RuleFor(r => r.PhoneNumber).Phone();
        RuleFor(r => r.RoleIds).Ids(required: true);
    }
}
