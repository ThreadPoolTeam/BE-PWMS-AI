using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application.Features.StartAuthenticatorSetup;

public sealed record StartAuthenticatorSetupRequest(string? Code);

/// <summary>The same secret twice: as the text of a QR code, and to type by hand when the camera does not work.</summary>
public sealed record AuthenticatorSetup(string SetupUri, string Secret);

internal sealed class StartAuthenticatorSetupValidator : AbstractValidator<StartAuthenticatorSetupRequest>
{
    public StartAuthenticatorSetupValidator() =>
        RuleFor(r => r.Code).Must(code => MailCode.Read(code) is not null).WithMessage("Mã xác thực không hợp lệ");
}

public interface IStartAuthenticatorSetup
{
    Task<AuthenticatorSetup> Execute(StartAuthenticatorSetupRequest request, string? challenge, OperationContext actor, CancellationToken ct);
}
