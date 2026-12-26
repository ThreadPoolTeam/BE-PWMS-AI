using FluentValidation;

namespace Authentication.Application.Features.CreateAdmin;

internal sealed record CreateAdminRequest(string UserName, string Email, string EmployeeCode, string FullName, string Department);

internal sealed class CreateAdminValidator : AbstractValidator<CreateAdminRequest>
{
    public CreateAdminValidator()
    {
        RuleFor(r => r.UserName).Identifier(64);
        RuleFor(r => r.Email).Email();
        RuleFor(r => r.EmployeeCode).Identifier(32);
        RuleFor(r => r.FullName).Text(150);
        RuleFor(r => r.Department).Text(100);
    }
}
