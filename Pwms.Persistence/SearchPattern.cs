using System.Text;

namespace Pwms.Persistence;

public static class SearchPattern
{
    private static readonly Dictionary<char, string> Letters = new()
    {
        ['a'] = "aàáảãạăằắẳẵặâầấẩẫậAÀÁẢÃẠĂẰẮẲẴẶÂẦẤẨẪẬ",
        ['d'] = "dđDĐ",
        ['e'] = "eèéẻẽẹêềếểễệEÈÉẺẼẸÊỀẾỂỄỆ",
        ['i'] = "iìíỉĩịIÌÍỈĨỊ",
        ['o'] = "oòóỏõọôồốổỗộơờớởỡợOÒÓỎÕỌÔỒỐỔỖỘƠỜỚỞỠỢ",
        ['u'] = "uùúủũụưừứửữựUÙÚỦŨỤƯỪỨỬỮỰ",
        ['y'] = "yỳýỷỹỵYỲÝỶỸỴ",
    };

    /// <summary>
    /// A PostgreSQL regular expression that finds Vietnamese text with or without its accents. Built here rather than
    /// with the unaccent extension, which the database account may not be allowed to install.
    /// </summary>
    public static string IgnoringAccents(string text)
    {
        var pattern = new StringBuilder();
        foreach (var rune in text.Trim().Normalize(NormalizationForm.FormC).EnumerateRunes())
        {
            // Only Vietnamese letters lose their marks: elsewhere a mark can make another letter, as in か and が.
            var letter = char.ToLowerInvariant(rune.ToString().Normalize(NormalizationForm.FormD)[0]);
            if (Letters.TryGetValue(letter is 'đ' ? 'd' : letter, out var forms)) pattern.Append('[').Append(forms).Append(']');
            else if (rune.IsAscii && !Rune.IsLetterOrDigit(rune) && rune.Value != ' ') pattern.Append('\\').Append(rune.ToString());
            else pattern.Append(rune.ToString());
        }

        return pattern.ToString();
    }
}
