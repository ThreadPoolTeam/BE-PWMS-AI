using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application.Features.ResetPassword;

public sealed record ResetPasswordRequest(string ResetToken, string NewPassword, string ConfirmPassword);

internal sealed class ResetPasswordValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordValidator()
    {
        RuleFor(r => r.ResetToken).NotEmpty().Length(64).WithMessage("Liên kết đặt lại mật khẩu không hợp lệ");
        RuleFor(r => r.NewPassword).NotEmpty().MaximumLength(SecurityPolicy.PasswordMaxLength)
            .WithMessage("Mật khẩu mới không hợp lệ");
        RuleFor(r => r.ConfirmPassword).Equal(r => r.NewPassword).NotEmpty().WithMessage("Mật khẩu xác nhận không khớp");
    }
}

public interface IResetPassword
{
    Task Execute(ResetPasswordRequest request, OperationContext actor, CancellationToken ct);
}
