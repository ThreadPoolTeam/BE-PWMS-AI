using System.Security.Claims;
using Authentication.Application;
using Authentication.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;

namespace Authentication.Presentation;

internal static class SessionCookies
{
    public const string Scheme = "PwmsSession";
    public const string AccessName = "__Host-pwms";
    public const string RefreshName = "__Secure-pwms-refresh";
    private const string AuthPath = "/api/v1/auth";

    public static async Task Write(HttpContext context, SessionGrant grant)
    {
        await context.SignInAsync(Scheme, Principal(grant.UserId, grant.SessionId), new AuthenticationProperties
        {
            IsPersistent = true,
            AllowRefresh = false,
            ExpiresUtc = grant.AccessExpiresAt,
        });
        var cookie = RefreshOptions();
        cookie.Expires = grant.RefreshExpiresAt;
        context.Response.Cookies.Append(RefreshName, grant.RefreshToken, cookie);
    }

    public static void ClearOnResponse(HttpContext context) =>
        context.Response.OnStarting(() =>
        {
            Clear(context);
            return Task.CompletedTask;
        });

    public static void Clear(HttpContext context)
    {
        context.Response.Cookies.Delete(AccessName, new CookieOptions
        {
            Path = "/", Secure = true, HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true,
        });
        context.Response.Cookies.Delete(RefreshName, RefreshOptions());
    }

    internal static ClaimsPrincipal Principal(Guid userId, Guid sessionId, SessionIdentity? current = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(Access.SessionClaim, sessionId.ToString())
        };
        if (current is not null)
        {
            claims.Add(new Claim(ClaimTypes.Name, current.Name));
            if (!current.EmailConfirmed) claims.Add(new Claim(Access.EmailVerificationClaim, "true"));
            if (current.MustChangePassword) claims.Add(new Claim(Access.PasswordChangeClaim, "true"));
            claims.AddRange(current.Permissions.Select(p => new Claim(Access.PermissionClaim, p)));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
    }

    private static CookieOptions RefreshOptions() => new()
    {
        Path = AuthPath, Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, IsEssential = true,
    };
}

internal sealed class SessionCookieEvents(Sessions sessions) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        if (context.Principal is not { } principal || !context.Request.Path.StartsWithSegments("/api/v1") ||
            IdentityController.IdClaim(principal, ClaimTypes.NameIdentifier) is not { } id ||
            IdentityController.IdClaim(principal, Access.SessionClaim) is not { } sessionId)
        {
            context.RejectPrincipal();
            return;
        }

        var identity = await sessions.Read(id, sessionId, context.HttpContext.RequestAborted);
        if (identity is null) context.RejectPrincipal();
        else context.ReplacePrincipal(SessionCookies.Principal(id, sessionId, identity));
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
