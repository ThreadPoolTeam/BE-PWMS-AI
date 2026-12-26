using System.Diagnostics;
using System.Security.Claims;
using Authentication.Application;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Authentication.Presentation;

[ApiController]
[ProducesResponseType<ProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(404)]
[ProducesResponseType<ProblemDetails>(406)]
[ProducesResponseType<ProblemDetails>(409)]
[ProducesResponseType<ProblemDetails>(413)]
[ProducesResponseType<ProblemDetails>(415)]
[ProducesResponseType<ProblemDetails>(422)]
[ProducesResponseType<ProblemDetails>(429)]
public abstract class IdentityController : ControllerBase
{
    protected OperationContext Actor => new(
        IdClaim(User, ClaimTypes.NameIdentifier), IdClaim(User, Access.SessionClaim), User.Identity?.Name,
        HttpContext.Connection.RemoteIpAddress?.MapToIPv4IfMapped().ToString(),
        Limit(Request.Headers.UserAgent.ToString(), 512),
        Activity.Current?.TraceId.ToString() ?? HttpContext.TraceIdentifier,
        !User.HasClaim(Access.EmailVerificationClaim, "true"));

    protected void NoStore() => Response.Headers.CacheControl = "no-store";

    internal static Guid? IdClaim(ClaimsPrincipal principal, string type) =>
        Guid.TryParse(principal.FindFirstValue(type), out var id) ? id : null;

    private static string? Limit(string value, int max) =>
        value.Length == 0 ? null : value[..Math.Min(value.Length, max)];
}

internal static class IpAddressExtensions
{
    public static System.Net.IPAddress MapToIPv4IfMapped(this System.Net.IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
