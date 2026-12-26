using System.Security.Cryptography;
using System.Text;

namespace Authentication.Infrastructure;

internal static class Secrets
{
    private const string PasswordAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";

    public static string Token() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public static byte[] HashToken(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public static bool IsToken(string? token) =>
        token is { Length: 64 } && token.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static string TemporaryPassword()
    {
        string password;
        do password = RandomNumberGenerator.GetString(PasswordAlphabet, 16);
        while (!password.Any(char.IsAsciiLetterUpper) || !password.Any(char.IsAsciiLetterLower) ||
               !password.Any(char.IsAsciiDigit));
        return password;
    }
}
