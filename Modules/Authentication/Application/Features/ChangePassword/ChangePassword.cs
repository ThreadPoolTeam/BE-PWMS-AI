using FluentValidation;

namespace Authentication.Application.Features.ChangePassword;

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword, string ConfirmPassword);

public interface IChangePassword
{
    Task Execute(ChangePasswordRequest request, OperationContext actor, CancellationToken ct);
}

internal sealed class ChangePasswordValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordValidator()
    {
        RuleFor(r => r.CurrentPassword).Password();
        RuleFor(r => r.NewPassword).Password();
        RuleFor(r => r.ConfirmPassword).Equal(r => r.NewPassword).NotEmpty().WithMessage("Mật khẩu xác nhận không khớp");
    }
}
