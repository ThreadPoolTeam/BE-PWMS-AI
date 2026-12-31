namespace Authentication.Domain;

/// <summary>Passwords that attackers try first: a well-known word dressed up with digits, or a keyboard pattern.</summary>
internal static class CommonPasswords
{
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "password", "passwords", "passw", "pass", "matkhau", "matkhaumoi", "newpassword", "mypassword", "changeme", "secret",
        "admin", "administrator", "adminpassword", "passwordadmin", "root", "user", "username", "guest", "test", "testing", "demo", "default",
        "login", "welcome", "hello", "xinchao", "letmein", "iloveyou", "anhyeuem", "emyeuanh", "loveyou", "vietnam", "hanoi",
        "saigon", "hochiminh", "khanhhoa", "nhatrang", "vanphong", "namvanphong", "pwms", "pwmsai", "company", "congty", "kho",
        "warehouse", "qwerty", "qwertyuiop", "qwert", "qwer", "asdf", "asdfgh", "asdfghjkl", "zxcv", "zxcvbn", "zxcvbnm",
        "qwerasdf", "qwerasdfzxcv", "qazwsx", "qazwsxedc", "abc", "abcd", "abcde", "abcdef", "abcdefgh", "abcabc", "aaa",
        "monkey", "dragon", "football", "baseball", "superman", "batman", "sunshine", "princess", "master", "shadow", "spring",
        "summer", "autumn", "winter", "google", "facebook", "samsung", "iphone", "computer", "internet", "manager", "nhanvien"
    };

    private static readonly HashSet<string> Patterns = new(StringComparer.Ordinal)
    {
        "1q2w3e4r5t", "1q2w3e4r5t6y", "1qaz2wsx3edc", "1qazxsw23edc", "q1w2e3r4t5", "q1w2e3r4t5y6", "a1b2c3d4e5", "a1b2c3d4e5f6",
        "1a2b3c4d5e", "1a2b3c4d5e6f", "zaq12wsxcde3", "123qweasdzxc", "qwe123asd456", "abc123def456", "123abc456def"
    };

    public static bool Contains(string password)
    {
        var text = password.Normalize().ToLowerInvariant();
        if (Patterns.Contains(text)) return true;

        // "P@ssw0rd123" is still "password": drop what surrounds the word, then undo the usual substitutions.
        var first = text.AsSpan().IndexOfAnyInRange('a', 'z');
        var last = text.AsSpan().LastIndexOfAnyInRange('a', 'z');
        if (first < 0) return false;
        var word = string.Concat(text[first..(last + 1)].Select(Undisguise).Where(char.IsLetter));
        return Words.Contains(word);
    }

    private static char Undisguise(char value) => value switch
    {
        '@' or '4' => 'a',
        '0' => 'o',
        '1' or '!' => 'i',
        '3' => 'e',
        '$' or '5' => 's',
        '7' => 't',
        _ => value
    };
}
