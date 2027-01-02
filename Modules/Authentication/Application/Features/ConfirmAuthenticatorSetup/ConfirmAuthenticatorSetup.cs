using Authentication.Domain;
using FluentValidation;

namespace Authentication.Application.Features.ConfirmAuthenticatorSetup;

public sealed record ConfirmAuthenticatorSetupRequest(string? Code);

/// <summary>The recovery codes are shown this one time. Only their hashes are stored.</summary>
public sealed record AuthenticatorLinkedResponse(bool EmailConfirmed, DateTimeOffset AccessExpiresAt, string[] RecoveryCodes);
public sealed record LinkedAuthenticator(SessionGrant Grant, string[] RecoveryCodes);

internal sealed class ConfirmAuthenticatorSetupValidator : AbstractValidator<ConfirmAuthenticatorSetupRequest>
{
    public ConfirmAuthenticatorSetupValidator() =>
        RuleFor(r => r.Code).Must(code => Totp.IsCode(code?.Trim())).WithMessage("Mã xác thực không hợp lệ");
}

public interface IConfirmAuthenticatorSetup
{
    Task<LinkedAuthenticator> Execute(ConfirmAuthenticatorSetupRequest request, string? challenge, OperationContext actor, CancellationToken ct);
}
