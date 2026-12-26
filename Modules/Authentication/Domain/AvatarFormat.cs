namespace Authentication.Domain;

public static class AvatarFormat
{
    public const int MaxBytes = 2 * 1024 * 1024;

    public static string? Extension(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (content.StartsWith(new byte[] { 255, 216, 255 })) return ".jpg";
        if (content.Length >= 12 && content[..4].SequenceEqual("RIFF"u8) && content[8..12].SequenceEqual("WEBP"u8))
            return ".webp";
        return null;
    }

    public static string? ContentType(string key) => Path.GetExtension(key) switch
    {
        ".png" => "image/png",
        ".jpg" => "image/jpeg",
        ".webp" => "image/webp",
        _ => null,
    };
}
