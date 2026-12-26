using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application.Features.ChangePassword;

public sealed record ChangePasswordRequest(string CurrentPassword, string? NewPassword, string? ConfirmPassword);

public interface IChangePassword
{
    Task Execute(ChangePasswordRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class ChangePasswordValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordValidator()
    {
        RuleFor(r => r.CurrentPassword).Password();
        RuleFor(r => r.NewPassword).MaximumLength(SecurityPolicy.PasswordMaxLength)
            .WithMessage("Mật khẩu mới không được vượt quá 128 ký tự");
        RuleFor(r => r.ConfirmPassword).MaximumLength(SecurityPolicy.PasswordMaxLength)
            .WithMessage("Mật khẩu xác nhận không được vượt quá 128 ký tự");
    }
}
