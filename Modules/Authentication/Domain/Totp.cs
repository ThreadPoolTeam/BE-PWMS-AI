using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Authentication.Domain;

/// <summary>RFC 6238 codes with the settings every authenticator app supports: SHA-1, 6 digits, 30 seconds.</summary>
internal static class Totp
{
    private const string Base32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int SecondsPerStep = 30;
    private const int AllowedDrift = 1;

    public static string NewSecret() => RandomNumberGenerator.GetString(Base32, 32);

    public static bool IsCode(string? input) => input is { Length: 6 } && input.All(char.IsAsciiDigit);

    public static string Code(string secret, DateTimeOffset now) => Code(Decode(secret), Step(now));

    /// <summary>The time step the code belongs to, or null. A step already used is refused, so a code works once.</summary>
    public static long? Match(string secret, string code, DateTimeOffset now, long? lastUsedStep)
    {
        var key = Decode(secret);
        var current = Step(now);
        long? matched = null;
        for (var step = current - AllowedDrift; step <= current + AllowedDrift; step++)
        {
            var same = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, step)), Encoding.ASCII.GetBytes(code));
            if (same && !(step <= lastUsedStep)) matched = step;
        }
        return matched;
    }

    public static string SetupUri(string secret, string email) =>
        $"otpauth://totp/2TY:{Uri.EscapeDataString(email)}?secret={secret}&issuer=2TY&algorithm=SHA1&digits=6&period={SecondsPerStep}";

    private static long Step(DateTimeOffset now) => now.ToUnixTimeSeconds() / SecondsPerStep;

    private static string Code(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0x0F;
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset, 4)) & 0x7FFFFFFF;
        return (number % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private static byte[] Decode(string secret)
    {
        var bytes = new byte[secret.Length * 5 / 8];
        for (int index = 0, buffer = 0, bits = 0, written = 0; index < secret.Length; index++)
        {
            buffer = (buffer << 5 | Base32.IndexOf(secret[index])) & 0xFFFF;
            bits += 5;
            if (bits < 8) continue;
            bits -= 8;
            bytes[written++] = (byte)(buffer >> bits);
        }
        return bytes;
    }
}
