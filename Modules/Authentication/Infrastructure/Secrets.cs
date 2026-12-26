using System.Security.Cryptography;
using System.Text;

namespace Authentication.Infrastructure;

internal static class Secrets
{
    public static string Token() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public static byte[] HashToken(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public static bool IsToken(string? token) =>
        token is { Length: 64 } && token.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static string TemporaryPassword() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(96)).Replace('+', '-').Replace('/', '_');
}
