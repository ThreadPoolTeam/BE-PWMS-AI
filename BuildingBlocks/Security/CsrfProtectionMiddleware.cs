using BuildingBlocks.Exceptions;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace BuildingBlocks.Security;

/// <summary>
/// The API authenticates with a cookie, so every state-changing request must come from an allowed origin
/// and carry an antiforgery token. Applied globally so a new endpoint cannot forget it.
/// </summary>
public sealed class CsrfProtectionMiddleware(RequestDelegate next, IAntiforgery antiforgery, IConfiguration configuration)
{
    public const string TokenHeader = "X-CSRF-TOKEN";

    private readonly string[] _allowedOrigins = configuration.GetSection("Security:AllowedOrigins").Get<string[]>() ?? [];

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var isSafe = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method);

        if (!isSafe && context.GetEndpoint()?.DisplayName != "405 HTTP Method Not Supported")
        {
            var origin = request.Headers.Origin.ToString();
            if (origin.Length > 0
                && !string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase)
                && !_allowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
            {
                throw new AppException(StatusCodes.Status403Forbidden, ApiCodes.OriginNotAllowed, "Nguồn gửi yêu cầu không được phép");
            }

            if (request.Headers[TokenHeader].Count != 1 || !await antiforgery.IsRequestValidAsync(context))
            {
                throw new AppException(StatusCodes.Status400BadRequest, ApiCodes.AntiforgeryFailed, "Phiên thao tác không hợp lệ, vui lòng tải lại trang");
            }
        }

        await next(context);
    }
}
