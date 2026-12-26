using FluentValidation;

namespace Authentication.Application.Features.ConfirmEmailVerification;

public sealed record ConfirmEmailVerificationRequest(string? Otp);

internal sealed class ConfirmEmailVerificationValidator : AbstractValidator<ConfirmEmailVerificationRequest>
{
    public ConfirmEmailVerificationValidator() =>
        RuleFor(r => r.Otp).Must(value => RequestRules.IsOtp(value?.Trim())).WithMessage("Mã xác thực không hợp lệ");
}

public interface IConfirmEmailVerification
{
    Task Execute(ConfirmEmailVerificationRequest request, OperationContext actor, CancellationToken ct);
}
