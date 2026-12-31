using FluentValidation;

namespace Authentication.Application.Features.CreateAdmin;

internal sealed record CreateAdminRequest(string Email, string EmployeeCode, string FullName, string Department,
    string Password, string ConfirmPassword);

internal sealed class CreateAdminValidator : AbstractValidator<CreateAdminRequest>
{
    public CreateAdminValidator()
    {
        RuleFor(r => r.Email).Email();
        RuleFor(r => r.EmployeeCode).EmployeeCode();
        RuleFor(r => r.FullName).PersonName();
        RuleFor(r => r.Department).Department();
    }
}
