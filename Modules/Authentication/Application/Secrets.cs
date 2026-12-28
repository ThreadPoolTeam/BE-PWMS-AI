using System.Security.Cryptography;
using System.Text;

namespace Authentication.Application;

internal static class Secrets
{
    public static string Token() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public static byte[] HashToken(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public static bool IsToken(string? token) => RequestRules.IsOpaqueToken(token);
}
