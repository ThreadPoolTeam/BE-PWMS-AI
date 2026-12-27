using FluentValidation;

namespace Authentication.Application.Features.CreateAdmin;

internal sealed record CreateAdminRequest(string Email, string EmployeeCode, string FullName, string Department,
    string Password, string ConfirmPassword);

internal sealed class CreateAdminValidator : AbstractValidator<CreateAdminRequest>
{
    public CreateAdminValidator()
    {
        RuleFor(r => r.Email).Email();
        RuleFor(r => r.EmployeeCode).Identifier(32);
        RuleFor(r => r.FullName).Text(150);
        RuleFor(r => r.Department).Text(100);
    }
}
