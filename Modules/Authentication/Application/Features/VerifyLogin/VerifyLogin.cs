using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application.Features.VerifyLogin;

/// <summary>The emailed code, the code in the authenticator app, or one of the recovery codes.</summary>
public sealed record VerifyLoginRequest(string? Code, bool RememberDevice = false);

public sealed record VerifiedLogin(SessionGrant Grant, string? DeviceToken);

internal sealed class VerifyLoginValidator : AbstractValidator<VerifyLoginRequest>
{
    public VerifyLoginValidator() => RuleFor(r => r.Code)
        .Must(code => Totp.IsCode(code?.Trim()) || MailCode.Read(code) is not null || MailCode.Read(code, RecoveryCode.Length) is not null)
        .WithMessage("Mã xác thực không hợp lệ");
}

public interface IVerifyLogin
{
    Task<VerifiedLogin> Execute(VerifyLoginRequest request, string? challenge, OperationContext actor, CancellationToken ct);
}
