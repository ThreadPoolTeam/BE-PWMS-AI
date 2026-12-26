using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application.Features.ResetPassword;

public sealed record ResetPasswordRequest(string ResetToken, string? NewPassword, string? ConfirmPassword);

internal sealed class ResetPasswordValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordValidator()
    {
        RuleFor(r => r.ResetToken).Must(value => RequestRules.IsOpaqueToken(value?.Trim()))
            .WithMessage("Mã đặt lại mật khẩu không hợp lệ");
        RuleFor(r => r.NewPassword).MaximumLength(SecurityPolicy.PasswordMaxLength)
            .WithMessage("Mật khẩu mới không được vượt quá 128 ký tự");
        RuleFor(r => r.ConfirmPassword).MaximumLength(SecurityPolicy.PasswordMaxLength)
            .WithMessage("Mật khẩu xác nhận không được vượt quá 128 ký tự");
    }
}

public interface IResetPassword
{
    Task Execute(ResetPasswordRequest request, OperationContext actor, CancellationToken ct);
}
