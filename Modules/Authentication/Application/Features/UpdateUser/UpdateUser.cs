using FluentValidation;

namespace Authentication.Application.Features.UpdateUser;

public sealed record UpdateUserRequest(int Version, string Email, string EmployeeCode, string FullName,
    string Department, string? PhoneNumber, string? Reason = null);

public interface IUpdateUser
{
    Task<UserView> Execute(Guid id, UpdateUserRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class UpdateUserValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserValidator()
    {
        RuleFor(r => r.Version).Version();
        RuleFor(r => r.Email).Email();
        RuleFor(r => r.EmployeeCode).Identifier(32);
        RuleFor(r => r.FullName).Text(150);
        RuleFor(r => r.Department).Text(100);
        RuleFor(r => r.PhoneNumber).Phone();
        RuleFor(r => r.Reason).Text(500, required: false);
    }
}
