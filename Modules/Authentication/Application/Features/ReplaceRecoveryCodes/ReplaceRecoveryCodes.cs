using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application.Features.ReplaceRecoveryCodes;

public sealed record ReplaceRecoveryCodesRequest(string? Code);

/// <summary>The codes are shown this one time. Only their hashes are stored.</summary>
public sealed record RecoveryCodesResponse(string[] RecoveryCodes);

internal sealed class ReplaceRecoveryCodesValidator : AbstractValidator<ReplaceRecoveryCodesRequest>
{
    public ReplaceRecoveryCodesValidator() =>
        RuleFor(r => r.Code).Must(code => Totp.IsCode(code?.Trim())).WithMessage("Mã xác thực không hợp lệ");
}

public interface IReplaceRecoveryCodes
{
    Task<RecoveryCodesResponse> Execute(ReplaceRecoveryCodesRequest request, OperationContext actor, CancellationToken ct);
}
