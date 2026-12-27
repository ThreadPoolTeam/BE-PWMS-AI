using Authentication.Application;
using BuildingBlocks.Exceptions;
using Microsoft.AspNetCore.Http;

namespace Authentication.Presentation;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class AllowAccountSetupAttribute : Attribute;

internal sealed class AccountSetupGate(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        if (context.Request.Path.StartsWithSegments("/api/v1") && endpoint is not null &&
            endpoint.Metadata.GetMetadata<AllowAccountSetupAttribute>() is null &&
            context.User.HasClaim(Access.EmailVerificationClaim, "true"))
            throw new AppException(403, IdentityCodes.EmailVerificationRequired, "Cần xác thực email");

        await next(context);
    }
}
