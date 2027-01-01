using FluentValidation;

namespace Authentication.Application.Features.Login;

public sealed record LoginRequest(string? Email, string? Password, string? TurnstileToken = null);
public sealed record LoginResponse(bool EmailConfirmed, DateTimeOffset AccessExpiresAt);

/// <summary>Exactly one is set: the session, or the login that still needs its second step.</summary>
public sealed record LoginResult(SessionGrant? Grant, PendingLogin? Pending);

internal sealed class LoginValidator : AbstractValidator<LoginRequest>
{
    public LoginValidator()
    {
        RuleFor(r => r.Email!).Email();
        RuleFor(r => r.Password).Must(p => p is { Length: > 0 and <= 128 }).WithMessage("Mật khẩu không hợp lệ");
        RuleFor(r => r.TurnstileToken).Text(2048, required: false);
    }
}

public interface ILogin
{
    Task<LoginResult> Execute(LoginRequest request, BrowserTokens browser, OperationContext actor, CancellationToken ct);
}
