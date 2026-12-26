using FluentValidation;

namespace Authentication.Application.Features.Login;

public sealed record LoginRequest(string? UserName, string? Password);
public sealed record LoginResponse(bool MustChangePassword, bool EmailConfirmed, DateTimeOffset AccessExpiresAt);

internal sealed class LoginValidator : AbstractValidator<LoginRequest>
{
    public LoginValidator()
    {
        RuleFor(r => r.UserName).Must(name => name?.Trim().Length is > 0 and <= 64)
            .WithMessage("Tên đăng nhập không hợp lệ");
        RuleFor(r => r.Password).Must(p => p is { Length: > 0 and <= 128 }).WithMessage("Mật khẩu không hợp lệ");
    }
}

public interface ILogin
{
    Task<SessionGrant> Execute(LoginRequest request, OperationContext actor, CancellationToken ct);
}
