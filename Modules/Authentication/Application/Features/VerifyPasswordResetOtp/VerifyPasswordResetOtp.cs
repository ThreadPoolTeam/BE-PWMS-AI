using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application.Features.VerifyPasswordResetOtp;

public sealed record VerifyPasswordResetOtpRequest(string? Email, string? Otp);
public sealed record ResetTokenResponse(string ResetToken);

internal sealed class VerifyPasswordResetOtpValidator : AbstractValidator<VerifyPasswordResetOtpRequest>
{
    public VerifyPasswordResetOtpValidator()
    {
        RuleFor(r => r.Email).Must(RequestRules.IsEmail).WithMessage("Địa chỉ email không hợp lệ");
        RuleFor(r => r.Otp).Must(value => MailCode.Read(value) is not null).WithMessage("Mã xác thực không hợp lệ");
    }
}

public interface IVerifyPasswordResetOtp
{
    Task<ResetTokenResponse> Execute(VerifyPasswordResetOtpRequest request, OperationContext actor, CancellationToken ct);
}
