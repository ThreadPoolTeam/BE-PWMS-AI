using System.Security.Cryptography;

namespace Authentication.Domain;

/// <summary>The 8-character code for actions that need no login. Letters and digits that look alike are left out.</summary>
internal static class MailCode
{
    public const int Length = 8;
    private const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    public static string New() => RandomNumberGenerator.GetString(Alphabet, Length);

    /// <summary>Null when the text cannot be a code. Case, spaces and hyphens do not matter.</summary>
    public static string? Read(string? input) => Read(input, Length);

    public static string Show(string code) => string.Join('-', code.Chunk(4).Select(part => new string(part)));

    internal static string New(int length) => RandomNumberGenerator.GetString(Alphabet, length);

    internal static string? Read(string? input, int length)
    {
        if (input is null || input.Length > 64) return null;
        var code = string.Concat(input.Where(c => c != '-' && !char.IsWhiteSpace(c))).ToUpperInvariant();
        return code.Length == length && code.All(Alphabet.Contains) ? code : null;
    }
}
