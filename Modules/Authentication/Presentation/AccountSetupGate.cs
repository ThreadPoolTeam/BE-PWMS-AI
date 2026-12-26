using Authentication.Application;
using BuildingBlocks.Exceptions;
using Microsoft.AspNetCore.Http;

namespace Authentication.Presentation;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class AllowAccountSetupAttribute : Attribute
{
    public bool EmailVerification { get; init; } = true;
    public bool PasswordChange { get; init; } = true;
}

internal sealed class AccountSetupGate(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        if (context.Request.Path.StartsWithSegments("/api/v1") && endpoint is not null)

        {
            var allow = endpoint.Metadata.GetMetadata<AllowAccountSetupAttribute>();
            if (allow?.EmailVerification != true && context.User.HasClaim(Access.EmailVerificationClaim, "true"))
                throw new AppException(403, IdentityCodes.EmailVerificationRequired, "Cần xác thực email");
            if (allow?.PasswordChange != true && context.User.HasClaim(Access.PasswordChangeClaim, "true") &&
                !context.User.HasClaim(Access.EmailVerificationClaim, "true"))
                throw new AppException(403, IdentityCodes.PasswordChangeRequired, "Cần đổi mật khẩu");
        }

        await next(context);
    }
}
