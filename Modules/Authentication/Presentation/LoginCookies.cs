using System.Security.Cryptography;
using Authentication.Application;
using Microsoft.AspNetCore.Http;

namespace Authentication.Presentation;

/// <summary>Cookies of a login in progress and of remembered devices. Scripts cannot read them.</summary>
internal static class LoginCookies
{
    public const string ChallengeName = "__Secure-pwms-login";
    public const string DevicePrefix = "__Secure-pwms-device-";
    private const int MaxDevices = 50;

    public static BrowserTokens Read(HttpRequest request) => new(request.Cookies[ChallengeName],
        [.. request.Cookies.Where(c => c.Key.StartsWith(DevicePrefix, StringComparison.Ordinal)).Take(MaxDevices).Select(c => c.Value)]);

    // The answer is an error response, and the error handler clears headers that were set earlier.
    public static void WriteChallengeOnResponse(HttpContext context, PendingLogin pending) =>
        context.Response.OnStarting(() =>
        {
            context.Response.Cookies.Append(ChallengeName, pending.Token, Options(pending.ExpiresAt));
            return Task.CompletedTask;
        });

    public static void ClearChallenge(HttpContext context) => context.Response.Cookies.Delete(ChallengeName, Options(null));

    /// <summary>One cookie per account, so people who share a computer do not replace each other's.</summary>
    public static void WriteDevice(HttpContext context, Guid userId, string token, DateTimeOffset expiresAt) =>
        context.Response.Cookies.Append(DevicePrefix + Convert.ToHexStringLower(SHA256.HashData(userId.ToByteArray())[..8]),
            token, Options(expiresAt));

    private static CookieOptions Options(DateTimeOffset? expires) => new()
    {
        Path = SessionCookies.AuthPath, Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, IsEssential = true, Expires = expires,
    };
}
