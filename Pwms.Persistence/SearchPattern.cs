using System.Globalization;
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
        foreach (var character in text.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            var letter = char.ToLowerInvariant(character) is 'đ' ? 'd' : char.ToLowerInvariant(character);
            if (Letters.TryGetValue(letter, out var forms)) pattern.Append('[').Append(forms).Append(']');
            else if (char.IsLetterOrDigit(character) || character == ' ') pattern.Append(character);
            else pattern.Append('\\').Append(character);
        }

        return pattern.ToString();
    }
}
