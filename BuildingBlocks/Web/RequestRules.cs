using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FluentValidation;
using PhoneNumbers;

namespace BuildingBlocks.Web;

public static partial class RequestRules
{
    public static IRuleBuilderOptions<T, string?> Text<T>(this IRuleBuilder<T, string?> rule, int max, bool required = true) =>
        rule.Must(value => string.IsNullOrWhiteSpace(value) ? !required
            : value.Trim().Length <= max && !value.Any(char.IsControl))
            .WithMessage("Nội dung không hợp lệ hoặc vượt quá độ dài cho phép");

    public static IRuleBuilderOptions<T, string> Identifier<T>(this IRuleBuilder<T, string> rule, int max) =>
        rule.Must(value => IsCode(value, max))
            .WithMessage("Mã chỉ gồm chữ không dấu, số và các dấu . _ -, mở đầu và kết thúc bằng chữ hoặc số");

    /// <summary>A code such as NV-001. Separators may sit between characters, never at either end.</summary>
    public static bool IsCode(string? value, int max)
    {
        var code = value?.Trim() ?? string.Empty;
        return code.Length > 0 && code.Length <= max && char.IsAsciiLetterOrDigit(code[0]) &&
            char.IsAsciiLetterOrDigit(code[^1]) && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
    }

    public static IRuleBuilderOptions<T, string> EmployeeCode<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(value => !string.IsNullOrWhiteSpace(value)).WithMessage("Nhập mã nhân viên")
            .Must(value => value.Trim().Length <= 32).WithMessage("Mã nhân viên tối đa 32 ký tự")
            .Must(value => IsCode(value, 32))
            .WithMessage("Mã chỉ gồm chữ không dấu, số và các dấu . _ -, mở đầu và kết thúc bằng chữ hoặc số");

    /// <summary>Trims, joins runs of whitespace into one space and composes Vietnamese marks (NFC).</summary>
    public static string CleanText(string? value) =>
        string.Join(' ', (value ?? string.Empty).Normalize(NormalizationForm.FormC)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static IRuleBuilderOptions<T, string> PersonName<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(value => !string.IsNullOrWhiteSpace(value)).WithMessage("Nhập họ tên")
            .Must(value => CleanText(value).Length <= 150).WithMessage("Họ tên tối đa 150 ký tự")
            .Must(IsPersonName).WithMessage("Họ tên chỉ gồm chữ cái, khoảng trắng và các dấu ' - . (cần ít nhất 2 chữ cái)");

    /// <summary>Letters of any script, with spaces, apostrophes, hyphens and dots between them. At least two letters.</summary>
    public static bool IsPersonName(string? value)
    {
        if (value is null || value.Any(char.IsControl)) return false;
        var runes = CleanText(value).EnumerateRunes().ToArray();
        return runes.Length > 0 && Rune.IsLetter(runes[0]) && runes.Count(Rune.IsLetter) >= 2 &&
            runes.All(r => Rune.IsLetter(r) || IsMark(r) || r.Value is ' ' or '\'' or '\u2019' or '-' or '.');
    }

    public static IRuleBuilderOptions<T, string> Department<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(value => !string.IsNullOrWhiteSpace(value)).WithMessage("Nhập bộ phận")
            .Must(value => CleanText(value).Length <= 100).WithMessage("Bộ phận tối đa 100 ký tự")
            .Must(IsDepartment).WithMessage("Bộ phận cần có chữ cái, chỉ dùng chữ, số, khoảng trắng và các dấu & - / . , ( )");

    /// <summary>Letters, digits and a few separators, with at least one letter.</summary>
    public static bool IsDepartment(string? value)
    {
        if (value is null || value.Any(char.IsControl)) return false;
        var runes = CleanText(value).EnumerateRunes().ToArray();
        return runes.Any(Rune.IsLetter) && runes.All(r => Rune.IsLetter(r) || IsMark(r) || Rune.IsDigit(r) ||
            r.Value is ' ' or '&' or '-' or '/' or '.' or ',' or '(' or ')');
    }

    private static bool IsMark(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark
        or UnicodeCategory.SpacingCombiningMark;

    public static bool IsEmail(string? value) => value is not null && value.Trim().Length <= 254 &&
        !value.Any(char.IsControl) && EmailPattern().IsMatch(value.Trim());

    public static IRuleBuilderOptions<T, string> Email<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(value => !string.IsNullOrWhiteSpace(value)).WithMessage("Nhập email")
            .Must(value => value.Trim().Length <= 254).WithMessage("Email tối đa 254 ký tự")
            .Must(IsEmail).WithMessage("Email chưa đúng dạng, ví dụ ten@congty.vn");
    public static IRuleBuilderOptions<T, string?> Phone<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(value => string.IsNullOrWhiteSpace(value) || !LostLeadingZero(value))
            .WithMessage("Số điện thoại thiếu số 0 đầu hoặc mã nước. Nếu dán từ Excel, đặt cột là Văn bản rồi nhập lại")
            .Must(value => string.IsNullOrWhiteSpace(value) || IsPhone(value))
            .WithMessage("Số điện thoại không đúng. Số Việt Nam gồm 10 số bắt đầu bằng 0, số nước khác ghi kèm mã nước, ví dụ +81 90 1234 5678");

    public static bool IsPhone(string value) => NormalizePhone(value) is not null;

    /// <summary>
    /// The number in international form, such as +84905123456, or null when it is not a mobile or landline number.
    /// A number without a country code is read as Vietnamese.
    /// </summary>
    public static string? NormalizePhone(string? value)
    {
        if (value is null || value.Any(char.IsControl)) return null;
        var text = value.Trim();
        // Letters and extensions are refused here, because the library would accept them.
        if (text.Length is 0 or > 32 || text.IndexOf('+', 1) >= 0 ||
            !text.All(c => char.IsAsciiDigit(c) || c is ' ' or '-' or '(' or ')' or '+'))
            return null;
        try
        {
            var phones = PhoneNumberUtil.GetInstance();
            var number = phones.Parse(text, "VN");
            return phones.IsValidNumber(number) && phones.GetNumberType(number) is PhoneNumberType.MOBILE
                or PhoneNumberType.FIXED_LINE or PhoneNumberType.FIXED_LINE_OR_MOBILE
                ? phones.Format(number, PhoneNumberFormat.E164) : null;
        }
        catch (NumberParseException)
        {
            return null;
        }
    }

    /// <summary>Empty stays empty, anything else is stored in international form.</summary>
    public static string? StoredPhone(string? value) => string.IsNullOrWhiteSpace(value) ? null : NormalizePhone(value);

    // Excel turns 0905123456 into the number 905123456 unless the column is text.
    private static bool LostLeadingZero(string value)
    {
        var digits = value.Trim();
        return digits.Length is >= 8 and <= 10 && digits.All(char.IsAsciiDigit) && digits[0] != '0';
    }

    public static IRuleBuilderOptions<T, int> Version<T>(this IRuleBuilder<T, int> rule) =>
        rule.GreaterThan(0).WithMessage("Phiên bản không hợp lệ");

    public static IRuleBuilderOptions<T, Guid[]> Ids<T>(this IRuleBuilder<T, Guid[]> rule, bool required) =>
        rule.Must(ids => ids is not null && (!required || ids.Length > 0) && ids.Length <= 100 &&
            !ids.Contains(Guid.Empty) && ids.Distinct().Count() == ids.Length)
            .WithMessage("Danh sách lựa chọn không hợp lệ");

    public const int MaxChoices = 100;

    /// <summary>Values of one filter condition, where any of them may match.</summary>
    public static IRuleBuilderOptions<T, TValue[]?> Choices<T, TValue>(this IRuleBuilder<T, TValue[]?> rule) =>
        rule.Must(values => values is null || values.Length <= MaxChoices &&
            !values.OfType<string>().Any(text => text.Any(char.IsControl))).WithMessage("Danh sách lựa chọn không hợp lệ");

    public static IRuleBuilderOptions<T, string> Password<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(value => value is { Length: > 0 and <= 128 })
            .WithMessage("Mật khẩu không hợp lệ");

    public static IRuleBuilderOptions<T, int> PageNumber<T>(this IRuleBuilder<T, int> rule) =>
        rule.InclusiveBetween(1, PagingRequest.MaxPage).WithMessage("Số trang không hợp lệ");

    public static IRuleBuilderOptions<T, int> PageSize<T>(this IRuleBuilder<T, int> rule) =>
        rule.InclusiveBetween(1, PagingRequest.MaxPageSize).WithMessage("Kích thước trang không hợp lệ");

    public static IRuleBuilderOptions<T, DateTimeOffset?> NotBefore<T>(this IRuleBuilder<T, DateTimeOffset?> rule,
        Func<T, DateTimeOffset?> start) =>
        rule.Must((request, end) => end is null || start(request) is not { } from || from <= end)
            .WithMessage("Thời điểm kết thúc phải sau thời điểm bắt đầu");

    public static bool IsOpaqueToken(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static bool IsOtp(string? code) => code is { Length: 6 } && code.All(char.IsAsciiDigit);

    public static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex(@"\A(?=[^@]{1,64}@)[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+(?:\.[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+)*@(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])\z")]
    private static partial Regex EmailPattern();

}
