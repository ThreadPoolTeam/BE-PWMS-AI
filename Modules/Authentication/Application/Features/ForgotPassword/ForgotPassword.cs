using FluentValidation;

namespace Authentication.Application.Features.ForgotPassword;

public sealed record ForgotPasswordRequest(string? Email, string? TurnstileToken = null);

internal sealed class ForgotPasswordValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordValidator() => RuleFor(r => r.Email).Must(RequestRules.IsEmail).WithMessage("Địa chỉ email không hợp lệ");
}

public interface IForgotPassword
{
    Task Execute(ForgotPasswordRequest request, OperationContext actor, CancellationToken ct);
}
